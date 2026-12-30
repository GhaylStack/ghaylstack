variable "name" {
    description = "Regional web ACL name, also used to derive metric names."
    type        = string

    validation {
        condition     = can(regex("^[A-Za-z0-9-]+$", var.name))
        error_message = "Use a nonempty name containing only ASCII letters, digits or hyphens."
    }
}

variable "alb_arn" {
    description = "Load balancer ARN for the optional regional association."
    type        = string
    default     = null
}

variable "associate_alb" {
    description = "Associate this ACL with the supplied load balancer. Requires a usable alb_arn."
    type        = bool
    default     = true
}

variable "description" {
    description = "ACL description. An empty string selects a description based on the name."
    type        = string
    default     = ""
}

variable "rate_limit" {
    description = "Request limit for a single source IP within the WAF evaluation window."
    type        = number
    default     = 2000

    validation {
        condition     = var.rate_limit >= 100 && var.rate_limit <= 20000000
        error_message = "Choose a per-IP limit between 100 and 20000000 requests."
    }
}

variable "common_ruleset_excluded_rules" {
    description = "Individual common rules whose action should be overridden to count requests."
    type        = list(string)
    default     = []
}

variable "enable_sqli_rule_set" {
    description = "Inspect requests with the managed SQL injection group."
    type        = bool
    default     = true
}

variable "enable_ip_reputation_rule_set" {
    description = "Include the managed Amazon IP reputation list."
    type        = bool
    default     = true
}

variable "enable_anonymous_ip_rule_set" {
    description = "Include the managed anonymous IP list."
    type        = bool
    default     = false
}

variable "enable_linux_rule_set" {
    description = "Include the managed Linux rule group."
    type        = bool
    default     = true
}

variable "enable_logging" {
    description = "Send WAF request logs to a dedicated CloudWatch Logs group."
    type        = bool
    default     = true
}

variable "log_retention_in_days" {
    description = "CloudWatch retention for WAF logs in days. Zero keeps records indefinitely."
    type        = number
    default     = 30

    validation {
        condition = contains([
            0, 1, 3, 5, 7, 14, 30, 60, 90, 120, 150, 180, 365, 400,
            545, 731, 1096, 1827, 2192, 2557, 2922, 3288, 3653
        ], var.log_retention_in_days)
        error_message = "Choose a supported log retention period or zero."
    }
}

variable "kms_key_id" {
    description = "Optional KMS key for the WAF log group."
    type        = string
    default     = null
}

variable "redacted_fields" {
    description = "Header names to redact in WAF logs. Use single_header for each type. Sampling is independent of log redaction."
    type = list(object({
        type = string
        name = string
    }))
    default = [
        { type = "single_header", name = "authorization" },
        { type = "single_header", name = "cookie" }
    ]
}

variable "tags" {
    description = "Tags for the ACL and its log group."
    type        = map(string)
    default     = {}
}
