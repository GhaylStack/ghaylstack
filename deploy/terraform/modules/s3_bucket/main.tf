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

resource "aws_s3_bucket_versioning" "this" {
    bucket = aws_s3_bucket.this.id

    versioning_configuration {
        status = var.versioning_enabled ? "Enabled" : "Suspended"
    }
}

resource "aws_s3_bucket_public_access_block" "this" {
    bucket = aws_s3_bucket.this.id

    block_public_acls       = true
    ignore_public_acls      = true
    block_public_policy     = !var.enable_public_read
    restrict_public_buckets = !var.enable_public_read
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

locals {
    bucket_arn         = "arn:aws:s3:::${aws_s3_bucket.this.bucket}"
    read_objects       = "${local.bucket_arn}/${var.public_read_prefix}*"
    bucket_and_objects = [local.bucket_arn, "${local.bucket_arn}/*"]
    transport_denials = [
        {
            Sid       = "EnforceSSLOnly"
            Effect    = "Deny"
            Principal = "*"
            Action    = "s3:*"
            Resource  = local.bucket_and_objects
            Condition = { Bool = { "aws:SecureTransport" = "false" } }
        },
        {
            Sid       = "EnforceTLSVersion"
            Effect    = "Deny"
            Principal = "*"
            Action    = "s3:*"
            Resource  = local.bucket_and_objects
            Condition = { NumericLessThan = { "s3:TlsVersion" = "1.2" } }
        }
    ]
}

resource "aws_s3_bucket_lifecycle_configuration" "this" {
    count      = length(var.lifecycle_rules) > 0 || var.enable_intelligent_tiering ? 1 : 0
    depends_on = [aws_s3_bucket_versioning.this]

    bucket = aws_s3_bucket.this.id

    dynamic "rule" {
        for_each = var.lifecycle_rules
        iterator = policy
        content {
            id     = policy.value.id
            status = policy.value.enabled ? "Enabled" : "Disabled"

            filter {
                prefix = policy.value.prefix
            }

            dynamic "transition" {
                for_each = policy.value.transitions
                content {
                    days          = transition.value.days
                    storage_class = transition.value.storage_class
                }
            }

            dynamic "noncurrent_version_transition" {
                for_each = policy.value.noncurrent_version_transitions
                iterator = previous
                content {
                    noncurrent_days = previous.value.days
                    storage_class   = previous.value.storage_class
                }
            }

            # A null duration yields no block. Keep the two version clocks independent.
            dynamic "expiration" {
                for_each = policy.value.expiration_days[*]
                content {
                    days = expiration.value
                }
            }

            dynamic "noncurrent_version_expiration" {
                for_each = policy.value.noncurrent_version_expiration_days[*]
                iterator = previous
                content {
                    noncurrent_days = previous.value
                }
            }

            dynamic "abort_incomplete_multipart_upload" {
                for_each = policy.value.abort_incomplete_multipart_upload_days[*]
                iterator = cleanup
                content {
                    days_after_initiation = cleanup.value
                }
            }
        }
    }

    dynamic "rule" {
        for_each = var.enable_intelligent_tiering ? [true] : []
        content {
            id     = "intelligent-tiering"
            status = "Enabled"

            filter {
                prefix = ""
            }

            transition {
                storage_class = "INTELLIGENT_TIERING"
            }
        }
    }
}

resource "aws_s3_bucket_cors_configuration" "this" {
    count = length(var.cors_rules) > 0 ? 1 : 0

    bucket = aws_s3_bucket.this.id

    dynamic "cors_rule" {
        for_each = var.cors_rules
        content {
            allowed_headers = cors_rule.value.allowed_headers
            allowed_methods = cors_rule.value.allowed_methods
            allowed_origins = cors_rule.value.allowed_origins
            expose_headers  = cors_rule.value.expose_headers
            max_age_seconds = cors_rule.value.max_age_seconds
        }
    }
}

locals {
    origin_id           = "s3-${aws_s3_bucket.this.bucket}"
    default_certificate = var.cloudfront_acm_certificate_arn == null
}

resource "aws_cloudfront_origin_access_control" "this" {
    count = var.enable_cloudfront ? 1 : 0

    name                              = "${aws_s3_bucket.this.bucket}-oac"
    description                       = "Access control for ${aws_s3_bucket.this.bucket}"
    origin_access_control_origin_type = "s3"
    signing_behavior                  = "always"
    signing_protocol                  = "sigv4"
}

resource "aws_cloudfront_distribution" "this" {
    count = var.enable_cloudfront ? 1 : 0

    enabled             = true
    comment             = var.cloudfront_comment == "" ? "Public assets for ${aws_s3_bucket.this.bucket}" : var.cloudfront_comment
    aliases             = var.cloudfront_aliases
    price_class         = var.cloudfront_price_class
    default_root_object = var.cloudfront_default_root_object
    http_version        = "http2and3"
    tags                = var.tags

    origin {
        origin_id                = local.origin_id
        domain_name              = aws_s3_bucket.this.bucket_regional_domain_name
        origin_access_control_id = aws_cloudfront_origin_access_control.this[0].id
    }

    default_cache_behavior {
        target_origin_id       = local.origin_id
        viewer_protocol_policy = "redirect-to-https"
        allowed_methods        = ["GET", "HEAD", "OPTIONS"]
        cached_methods         = ["GET", "HEAD"]
        compress               = true

        cache_policy_id          = var.cloudfront_cache_policy_id
        origin_request_policy_id = var.cloudfront_origin_request_policy_id

        dynamic "forwarded_values" {
            for_each = var.cloudfront_cache_policy_id == null ? [true] : []
            content {
                query_string = false
                cookies {
                    forward = "none"
                }
            }
        }
    }

    restrictions {
        geo_restriction {
            restriction_type = var.cloudfront_geo_restriction_type
            locations        = var.cloudfront_geo_restriction_locations
        }
    }

    viewer_certificate {
        cloudfront_default_certificate = local.default_certificate
        acm_certificate_arn            = var.cloudfront_acm_certificate_arn
        ssl_support_method             = local.default_certificate ? null : "sni-only"
        minimum_protocol_version       = local.default_certificate ? null : "TLSv1.2_2021"
    }
}

locals {
    anonymous_read = var.enable_public_read && var.public_read_prefix != "" ? [{
        Sid       = "AllowPublicReadUploads"
        Effect    = "Allow"
        Principal = "*"
        Action    = ["s3:GetObject"]
        Resource  = local.read_objects
    }] : []

    # An empty prefix here gives this distribution access to every object.
    origin_read = var.enable_cloudfront ? [{
        Sid       = "AllowCloudFrontRead"
        Effect    = "Allow"
        Principal = { Service = "cloudfront.amazonaws.com" }
        Action    = ["s3:GetObject"]
        Resource  = local.read_objects
        Condition = {
            StringEquals = { "AWS:SourceArn" = aws_cloudfront_distribution.this[0].arn }
        }
    }] : []
}

resource "aws_s3_bucket_policy" "this" {
    depends_on = [aws_s3_bucket_public_access_block.this]

    bucket = aws_s3_bucket.this.id
    policy = jsonencode({
        Version = "2012-10-17"
        Statement = concat(
            local.transport_denials,
            local.anonymous_read,
            local.origin_read,
            var.additional_bucket_policy_statements
        )
    })
}
