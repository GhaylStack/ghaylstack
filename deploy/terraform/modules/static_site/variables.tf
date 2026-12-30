variable "name" {
    description = "Bucket name, also used for the CloudFront origin and access control."
    type        = string

    validation {
        condition     = can(regex("^[a-z0-9][a-z0-9.-]*[a-z0-9]$", var.name))
        error_message = "Begin and end the site name with a lowercase letter or digit. Dots and hyphens are allowed between them."
    }
}

variable "force_destroy" {
    description = "Allow bucket deletion even when objects remain."
    type        = bool
    default     = false
}

variable "versioning_enabled" {
    description = "Enable bucket versioning. When disabled the requested status is Suspended."
    type        = bool
    default     = false
}

variable "kms_key_arn" {
    description = "KMS key for bucket encryption. Null selects S3-managed AES256 encryption."
    type        = string
    default     = null
}

variable "price_class" {
    description = "CloudFront price class for this site."
    type        = string
    default     = "PriceClass_100"

    validation {
        condition     = contains(["PriceClass_100", "PriceClass_200", "PriceClass_All"], var.price_class)
        error_message = "Set price_class to PriceClass_100, PriceClass_200 or PriceClass_All."
    }
}

variable "default_root_object" {
    description = "Object served for requests to the site root."
    type        = string
    default     = "index.html"
}

variable "aliases" {
    description = "Alternate hostnames for the distribution. The first hostname determines the public URL."
    type        = list(string)
    default     = []
}

variable "acm_certificate_arn" {
    description = "ACM certificate in us-east-1 for alternate hostnames. Null selects the default CloudFront certificate."
    type        = string
    default     = null

    validation {
        condition     = var.acm_certificate_arn == null || var.acm_certificate_arn == "" || can(regex("^arn:aws:acm:us-east-1:", var.acm_certificate_arn))
        error_message = "A custom certificate must use the ACM ARN prefix for us-east-1."
    }
}

variable "minimum_protocol_version" {
    description = "Viewer TLS security policy for a custom certificate."
    type        = string
    default     = "TLSv1.2_2021"
}

variable "spa_fallback_enabled" {
    description = "Serve the application entry point for missing or inaccessible objects."
    type        = bool
    default     = true
}

variable "spa_fallback_path" {
    description = "Response page path returned by the SPA error mappings."
    type        = string
    default     = "/index.html"
}

variable "cache_policy_name" {
    description = "CloudFront cache policy name for ordinary site content."
    type        = string
    default     = "Managed-CachingOptimized"
}

variable "response_headers_policy_id" {
    description = "Explicit policy ID for every cache behavior. Takes precedence over managed header settings."
    type        = string
    default     = null
}

variable "security_headers_enabled" {
    description = "Look up a managed headers policy when no explicit ID is supplied."
    type        = bool
    default     = true
}

variable "response_headers_policy_name" {
    description = "Managed response headers policy name to look up."
    type        = string
    default     = "Managed-SecurityHeadersPolicy"
}

variable "geo_restriction_type" {
    description = "Geographic access mode for the distribution."
    type        = string
    default     = "none"

    validation {
        condition     = contains(["none", "whitelist", "blacklist"], var.geo_restriction_type)
        error_message = "Set geo_restriction_type to none, whitelist or blacklist."
    }
}

variable "geo_restriction_locations" {
    description = "Country codes used by the geographic access policy."
    type        = list(string)
    default     = []
}

variable "comment" {
    description = "Distribution comment. An empty string uses a description based on the bucket name."
    type        = string
    default     = ""
}

variable "runtime_config" {
    description = "Public JSON configuration delivered to browsers. Omit or set to null to skip it. Never include secrets."
    type        = any
    default     = null
}

variable "runtime_config_object_key" {
    description = "S3 object key and CloudFront cache pattern for the public configuration."
    type        = string
    default     = "config.json"
}

variable "tags" {
    description = "Tags for the site bucket and distribution."
    type        = map(string)
    default     = {}
}
