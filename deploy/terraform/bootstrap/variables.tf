variable "region" {
    description = "Region in which to create the state bucket."
    type        = string

    validation {
        condition     = can(regex("^[a-z]{2}-[a-z]+-[0-9]$", var.region))
        error_message = "Use a region with two lowercase letters, a lowercase location and one digit, separated by hyphens."
    }
}

variable "bucket_name" {
    description = "Globally unique state bucket name. Renaming requires a separate state migration."
    type        = string

    validation {
        condition     = can(regex("^[a-z0-9][a-z0-9.-]*[a-z0-9]$", var.bucket_name))
        error_message = "Use at least two lowercase letters or digits. Dots and hyphens may appear between them."
    }
}

variable "kms_key_arn" {
    description = "Existing KMS key for state objects. Null selects S3-managed encryption."
    type        = string
    default     = null
}

variable "state_version_retention_days" {
    description = "Number of days to retain a superseded version of a state object."
    type        = number
    default     = 90

    validation {
        condition     = var.state_version_retention_days >= 1
        error_message = "Retain noncurrent state versions for at least one day."
    }
}
