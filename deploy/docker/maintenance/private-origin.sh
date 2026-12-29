#!/bin/sh
# Dedicated, isolated development store only. Quiesce all other policy writers.
set +x +v
set -uf

fail() {
    printf 'Private origin: %s\n' "$1" >&2
    exit 1
}

[ "$#" -eq 0 ] || fail 'Unexpected arguments.'
[ -n "${AWS_ACCESS_KEY_ID:-}" ] && [ -n "${AWS_SECRET_ACCESS_KEY:-}" ] ||
    fail 'Missing runtime credentials.'

unset AWS_PROFILE AWS_DEFAULT_PROFILE AWS_ENDPOINT_URL AWS_ENDPOINT_URL_S3
unset HTTP_PROXY HTTPS_PROXY ALL_PROXY http_proxy https_proxy all_proxy
export LC_ALL=C AWS_PAGER='' AWS_CLI_AUTO_PROMPT=off AWS_EC2_METADATA_DISABLED=true
# Select stable service diagnostics across CLI v2 releases. Unknown formats fail closed.
export AWS_CLI_ERROR_FORMAT=legacy
export AWS_CONFIG_FILE=/dev/null AWS_SHARED_CREDENTIALS_FILE=/dev/null
export AWS_DEFAULT_REGION=us-east-1 AWS_REGION=us-east-1 AWS_MAX_ATTEMPTS=1

# Capture both channels. Never relay a provider message, policy or credential.
request() {
    status=0
    reply=$(aws --endpoint-url http://rustfs:9000 --region us-east-1 \
        --cli-connect-timeout 3 --cli-read-timeout 5 --no-cli-pager \
        s3api "$@" --bucket ghaylstack-uploads 2>&1) || status=$?
}

lf='
'
cr=$(printf '\r')
service_error() {
    [ "$status" -eq 254 ] || return 1
    # CLI v2 may prefix its single diagnostic line with a blank line.
    diagnostic=${reply#"$lf"}
    diagnostic=${diagnostic#'aws: [ERROR]: '}
    case $diagnostic in
        *"$lf"*|*"$cr"*) return 1 ;;
        "An error occurred ($1) when calling the $2 operation: "?*) return 0 ;;
        # A single permitted attempt can include the SDK's zero-retry suffix.
        "An error occurred ($1) when calling the $2 operation (reached max retries: 0): "?*) return 0 ;;
        *) return 1 ;;
    esac
}

wait_for_bucket() {
    remaining=20
    attempted=no
    while [ "$remaining" -gt 0 ]; do
        request head-bucket
        [ "$status" -ne 0 ] || return 0
        if service_error 404 HeadBucket || service_error NoSuchBucket HeadBucket; then
            if [ "$attempted" = no ]; then
                attempted=yes
                request create-bucket
                # A peer may have won the race. Require a successful signed HEAD.
                continue
            fi
        elif service_error 403 HeadBucket || service_error AccessDenied HeadBucket; then
            fail 'Bucket access denied.'
        fi
        remaining=$((remaining - 1))
        [ "$remaining" -eq 0 ] || sleep 1 || fail 'Readiness delay failed.'
    done
    fail 'Bucket readiness could not be confirmed.'
}

# Match a closed grammar, never arbitrary JSON. Consume RFC 8259 whitespace
# only between tokens. Reject escapes, extra fields and repeated keys.
space=$(printf ' \t\n\r')
trim() {
    rest=${rest#"${rest%%[!"$space"]*}"}
}

take() {
    case $rest in
        "$1"*) rest=${rest#"$1"}; trim ;;
        *) return 1 ;;
    esac
}

one() {
    if take '['; then
        take "$1" && take ']'
    else
        take "$1"
    fi
}

anonymous() {
    take '"*"' || {
        take '{' && take '"AWS"' && take ':' && one '"*"' && take '}'
    }
}

statement() {
    effect=0 principal=0 action=0 resource=0
    take '{' || return 1
    while :; do
        if take '"Effect"'; then
            [ "$effect" = 0 ] && take ':' && take '"Allow"' || return 1
            effect=1
        elif take '"Principal"'; then
            [ "$principal" = 0 ] && take ':' && anonymous || return 1
            principal=1
        elif take '"Action"'; then
            [ "$action" = 0 ] && take ':' && one '"s3:GetObject"' || return 1
            action=1
        elif take '"Resource"'; then
            [ "$resource" = 0 ] && take ':' &&
                one '"arn:aws:s3:::ghaylstack-uploads/public/*"' || return 1
            resource=1
        else
            return 1
        fi
        take ',' || break
    done
    [ "$effect$principal$action$resource" = 1111 ] && take '}'
}

version_member() {
    take '"Version"' && take ':' && take '"2012-10-17"'
}

statement_member() {
    take '"Statement"' && take ':' || return 1
    if take '['; then
        statement && take ']'
    else
        statement
    fi
}

recognized() {
    [ "${#reply}" -le 20480 ] || return 1
    rest=$reply
    trim
    take '{' || return 1
    case $rest in
        '"Version"'*) version_member && take ',' && statement_member || return 1 ;;
        *) statement_member && take ',' && version_member || return 1 ;;
    esac
    take '}' && [ -z "$rest" ]
}

read_policy() {
    request get-bucket-policy --query Policy --output text
    if service_error NoSuchBucketPolicy GetBucketPolicy; then
        state=absent
    elif [ "$status" -ne 0 ]; then
        fail 'Policy lookup failed.'
    elif recognized; then
        state=legacy
    else
        fail 'Unrecognized policy. Operator review required.'
    fi
}

wait_for_bucket
read_policy
if [ "$state" = legacy ]; then
    # S3 offers no conditional policy delete. Only identical initializers may race.
    read_policy
    if [ "$state" = legacy ]; then
        request delete-bucket-policy
        deleted=no
        if [ "$status" -eq 0 ] || service_error NoSuchBucketPolicy DeleteBucketPolicy; then
            deleted=yes
        fi
        read_policy
        [ "$deleted" = yes ] && [ "$state" = absent ] ||
            fail 'Policy removal could not be confirmed.'
    fi
fi
printf '%s\n' 'Private origin: bucket exists and policy is absent.'
