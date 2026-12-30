terraform {
    required_version = ">= 1.15.4"

    required_providers {
        aws = {
            source  = "hashicorp/aws"
            version = "~> 6.74"
        }
    }

    # Keep this root's state independent of the bucket it manages.
    backend "local" {}
}

provider "aws" {
    region = var.region

    default_tags {
        tags = {
            ManagedBy = "terraform"
            Purpose   = "terraform-state"
        }
    }
}

resource "aws_s3_bucket" "tf_state" {
    bucket = var.bucket_name
    tags = {
        Name        = var.bucket_name
        Description = "Terraform state storage"
    }

    lifecycle {
        prevent_destroy = true
    }
}

resource "aws_s3_bucket_versioning" "tf_state" {
    bucket = aws_s3_bucket.tf_state.id

    versioning_configuration {
        status = "Enabled"
    }
}

resource "aws_s3_bucket_public_access_block" "tf_state" {
    bucket = aws_s3_bucket.tf_state.id

    block_public_acls       = true
    ignore_public_acls      = true
    block_public_policy     = true
    restrict_public_buckets = true
}

resource "aws_s3_bucket_server_side_encryption_configuration" "tf_state" {
    bucket = aws_s3_bucket.tf_state.id

    rule {
        bucket_key_enabled = var.kms_key_arn != null

        apply_server_side_encryption_by_default {
            sse_algorithm     = var.kms_key_arn == null ? "AES256" : "aws:kms"
            kms_master_key_id = var.kms_key_arn
        }
    }
}

locals {
    bucket_and_objects = [aws_s3_bucket.tf_state.arn, "${aws_s3_bucket.tf_state.arn}/*"]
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

resource "aws_s3_bucket_policy" "tf_state" {
    depends_on = [aws_s3_bucket_public_access_block.tf_state]

    bucket = aws_s3_bucket.tf_state.id
    policy = jsonencode({
        Version   = "2012-10-17"
        Statement = local.transport_denials
    })
}

resource "aws_s3_bucket_lifecycle_configuration" "tf_state" {
    depends_on = [aws_s3_bucket_versioning.tf_state]

    bucket = aws_s3_bucket.tf_state.id

    rule {
        id     = "abort-incomplete-uploads"
        status = "Enabled"

        filter {
            prefix = ""
        }

        abort_incomplete_multipart_upload {
            days_after_initiation = 7
        }
    }

    rule {
        id     = "noncurrent-version-expiration"
        status = "Enabled"

        filter {
            prefix = ""
        }

        noncurrent_version_expiration {
            noncurrent_days = var.state_version_retention_days
        }
    }

    # A live lock must survive regardless of its age.
    rule {
        id     = "lockfile-cleanup"
        status = "Enabled"

        filter {
            prefix = ""
        }

        expiration {
            expired_object_delete_marker = true
        }
    }
}

output "state_bucket_name" {
    description = "Bucket used by application backends."
    value       = aws_s3_bucket.tf_state.id
}

output "state_bucket_arn" {
    description = "State bucket ARN for access policies."
    value       = aws_s3_bucket.tf_state.arn
}

output "state_bucket_region" {
    description = "Region for the S3 backend."
    value       = var.region
}

output "backend_config" {
    description = "Shared backend settings. Each application supplies its own state key."
    value = {
        bucket       = aws_s3_bucket.tf_state.id
        region       = var.region
        encrypt      = true
        use_lockfile = true
    }
}

output "backend_config_hcl" {
    description = "Illustrative backend only. Preserve the existing key when reconnecting an application."
    value       = <<-HCL
        terraform {
            backend "s3" {
                bucket       = "${aws_s3_bucket.tf_state.id}"
                key          = "<environment>/<region>/terraform.tfstate"
                region       = "${var.region}"
                encrypt      = true
                use_lockfile = true
            }
        }
    HCL
}
