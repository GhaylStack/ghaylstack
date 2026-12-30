resource "aws_s3_bucket" "this" {
    bucket        = var.name
    force_destroy = var.force_destroy
    tags          = merge(var.tags, { Name = var.name })
}

resource "aws_s3_bucket_ownership_controls" "this" {
    bucket = aws_s3_bucket.this.id

    rule {
        object_ownership = "BucketOwnerEnforced"
    }
}

resource "aws_s3_bucket_public_access_block" "this" {
    bucket = aws_s3_bucket.this.id

    block_public_acls       = true
    ignore_public_acls      = true
    block_public_policy     = true
    restrict_public_buckets = true
}

resource "aws_s3_bucket_versioning" "this" {
    bucket = aws_s3_bucket.this.id

    versioning_configuration {
        status = var.versioning_enabled ? "Enabled" : "Suspended"
    }
}

resource "aws_s3_bucket_server_side_encryption_configuration" "this" {
    bucket = aws_s3_bucket.this.id

    rule {
        bucket_key_enabled = var.kms_key_arn != null

        apply_server_side_encryption_by_default {
            sse_algorithm     = var.kms_key_arn == null ? "AES256" : "aws:kms"
            kms_master_key_id = var.kms_key_arn
        }
    }
}

resource "aws_cloudfront_origin_access_control" "this" {
    name                              = "${var.name}-oac"
    description                       = "OAC for ${var.name}"
    origin_access_control_origin_type = "s3"
    signing_behavior                  = "always"
    signing_protocol                  = "sigv4"
}

data "aws_cloudfront_cache_policy" "assets" {
    name = var.cache_policy_name
}

data "aws_cloudfront_cache_policy" "disabled" {
    name = "Managed-CachingDisabled"
}

data "aws_cloudfront_response_headers_policy" "security" {
    count = var.response_headers_policy_id == null && var.security_headers_enabled ? 1 : 0
    name  = var.response_headers_policy_name
}

locals {
    origin_id          = "s3-${var.name}"
    custom_certificate = var.acm_certificate_arn != null
    allowed_methods    = ["GET", "HEAD", "OPTIONS"]
    cached_methods     = ["GET", "HEAD"]

    managed_headers   = one(data.aws_cloudfront_response_headers_policy.security[*].id)
    headers_policy_id = var.response_headers_policy_id == null ? local.managed_headers : var.response_headers_policy_id

    # Even an empty JSON object is a configured payload.
    publish_config = var.runtime_config != null
    config_json    = jsonencode(var.runtime_config)
}

resource "aws_cloudfront_distribution" "this" {
    enabled             = true
    is_ipv6_enabled     = true
    http_version        = "http2and3"
    aliases             = var.aliases
    price_class         = var.price_class
    default_root_object = var.default_root_object
    comment             = var.comment != "" ? var.comment : "Static site for ${var.name}"
    tags                = var.tags

    origin {
        origin_id                = local.origin_id
        domain_name              = aws_s3_bucket.this.bucket_regional_domain_name
        origin_access_control_id = aws_cloudfront_origin_access_control.this.id
    }

    default_cache_behavior {
        target_origin_id           = local.origin_id
        viewer_protocol_policy     = "redirect-to-https"
        allowed_methods            = local.allowed_methods
        cached_methods             = local.cached_methods
        compress                   = true
        cache_policy_id            = data.aws_cloudfront_cache_policy.assets.id
        response_headers_policy_id = local.headers_policy_id
    }

    dynamic "ordered_cache_behavior" {
        for_each = local.publish_config ? [var.runtime_config_object_key] : []

        content {
            path_pattern               = ordered_cache_behavior.value
            target_origin_id           = local.origin_id
            viewer_protocol_policy     = "redirect-to-https"
            allowed_methods            = local.allowed_methods
            cached_methods             = local.cached_methods
            compress                   = true
            cache_policy_id            = data.aws_cloudfront_cache_policy.disabled.id
            response_headers_policy_id = local.headers_policy_id
        }
    }

    dynamic "custom_error_response" {
        for_each = var.spa_fallback_enabled ? [403, 404] : []

        content {
            error_code            = custom_error_response.value
            response_code         = 200
            response_page_path    = var.spa_fallback_path
            error_caching_min_ttl = 10
        }
    }

    restrictions {
        geo_restriction {
            restriction_type = var.geo_restriction_type
            locations        = var.geo_restriction_locations
        }
    }

    viewer_certificate {
        cloudfront_default_certificate = local.custom_certificate ? null : true
        acm_certificate_arn            = var.acm_certificate_arn
        ssl_support_method             = local.custom_certificate ? "sni-only" : null
        minimum_protocol_version       = local.custom_certificate ? var.minimum_protocol_version : null
    }
}

resource "aws_s3_bucket_policy" "this" {
    depends_on = [aws_s3_bucket_public_access_block.this]

    bucket = aws_s3_bucket.this.id
    policy = jsonencode({
        Version = "2012-10-17"
        Statement = [
            {
                Sid       = "AllowCloudFrontRead"
                Effect    = "Allow"
                Principal = { Service = "cloudfront.amazonaws.com" }
                Action    = "s3:GetObject"
                Resource  = "${aws_s3_bucket.this.arn}/*"
                Condition = {
                    StringEquals = {
                        "AWS:SourceArn" = aws_cloudfront_distribution.this.arn
                    }
                }
            },
            {
                Sid       = "EnforceSSLOnly"
                Effect    = "Deny"
                Principal = "*"
                Action    = "s3:*"
                Resource  = [aws_s3_bucket.this.arn, "${aws_s3_bucket.this.arn}/*"]
                Condition = {
                    Bool = { "aws:SecureTransport" = "false" }
                }
            }
        ]
    })
}

# This object is public through the distribution. Its digest tracks content
# changes and is independent of the cache policy.
resource "aws_s3_object" "runtime_config" {
    count = local.publish_config ? 1 : 0

    bucket        = aws_s3_bucket.this.id
    key           = var.runtime_config_object_key
    content       = local.config_json
    etag          = md5(local.config_json)
    content_type  = "application/json"
    cache_control = "no-store"
}
