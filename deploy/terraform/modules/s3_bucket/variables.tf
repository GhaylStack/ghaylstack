variable "name" {
    description = "Bucket name used by clients and by the optional CloudFront origin."
    type        = string

    validation {
        condition     = can(regex("^[a-z0-9][a-z0-9.-]*[a-z0-9]$", var.name))
        error_message = "Use at least two lowercase letters or digits. Dots and hyphens may appear between them."
    }
}

variable "force_destroy" {
    description = "Allow deletion of the bucket even if it contains objects."
    type        = bool
    default     = false
}

variable "versioning_enabled" {
    description = "Keep new versions when objects are overwritten. Disabling suspends versioning."
    type        = bool
    default     = true
}

variable "kms_key_arn" {
    description = "Existing KMS key for default object encryption. Null selects S3-managed encryption."
    type        = string
    default     = null
}

variable "enable_public_read" {
    description = "Permit direct anonymous reads of objects under a nonempty public prefix."
    type        = bool
    default     = false
}

variable "public_read_prefix" {
    description = "Key prefix for direct and CloudFront reads. An empty prefix exposes all keys through an enabled distribution."
    type        = string
    default     = "public/"
}

variable "enable_intelligent_tiering" {
    description = "Add a bucket-wide transition to intelligent tiering."
    type        = bool
    default     = false
}

variable "lifecycle_rules" {
    description = "Per-prefix retention, storage transitions and multipart cleanup rules."
    type        = list(object({
        id                                     = string
        enabled                                = optional(bool, true)
        prefix                                 = optional(string, "")
        expiration_days                        = optional(number)
        noncurrent_version_expiration_days     = optional(number)
        abort_incomplete_multipart_upload_days = optional(number, 7)
        transitions = optional(list(object({
            days          = number
            storage_class = string
        })), [])
        noncurrent_version_transitions = optional(list(object({
            days          = number
            storage_class = string
        })), [])
    }))
    default     = []
}

variable "cors_rules" {
    description = "Browser request rules for the bucket, independent of retention and viewer access."
    type        = list(object({
        allowed_headers = optional(list(string), ["*"])
        allowed_methods = list(string)
        allowed_origins = list(string)
        expose_headers  = optional(list(string), [])
        max_age_seconds = optional(number, 3000)
    }))
    default     = []
}

variable "enable_cloudfront" {
    description = "Serve the selected prefix through a distribution with signed origin requests."
    type        = bool
    default     = false
}

variable "cloudfront_price_class" {
    description = "Edge location price class for the distribution."
    type        = string
    default     = "PriceClass_100"

    validation {
        condition     = contains(["PriceClass_100", "PriceClass_200", "PriceClass_All"], var.cloudfront_price_class)
        error_message = "Choose PriceClass_100, PriceClass_200 or PriceClass_All."
    }
}

variable "cloudfront_comment" {
    description = "Optional distribution description. An empty value derives the comment from the bucket."
    type        = string
    default     = ""
}

variable "cloudfront_default_root_object" {
    description = "Object returned for requests at the distribution root."
    type        = string
    default     = ""
}

variable "cloudfront_aliases" {
    description = "Alternate viewer hostnames. Manage the associated DNS records separately."
    type        = list(string)
    default     = []
}

variable "cloudfront_acm_certificate_arn" {
    description = "Viewer certificate ARN. Null selects the CloudFront default certificate."
    type        = string
    default     = null
}

variable "cloudfront_cache_policy_id" {
    description = "Cache policy ID. Null disables query and cookie forwarding through the legacy settings."
    type        = string
    default     = null
}

variable "cloudfront_origin_request_policy_id" {
    description = "Optional policy ID controlling request fields sent to the origin."
    type        = string
    default     = null
}

variable "cloudfront_geo_restriction_type" {
    description = "Country restriction mode for viewer requests."
    type        = string
    default     = "none"

    validation {
        condition     = contains(["none", "whitelist", "blacklist"], var.cloudfront_geo_restriction_type)
        error_message = "Choose none, whitelist or blacklist."
    }
}

variable "cloudfront_geo_restriction_locations" {
    description = "Country codes to evaluate in the selected restriction mode."
    type        = list(string)
    default     = []
}

variable "additional_bucket_policy_statements" {
    description = "Additional IAM statements appended verbatim. Review their scope before use."
    type        = any
    default     = []
}

variable "tags" {
    description = "Tags shared by the resources in this module."
    type        = map(string)
    default     = {}
}
