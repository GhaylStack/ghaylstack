variable "name" {
    description = "Cluster name used by services and capacity provider associations."
    type        = string

    validation {
        condition     = can(regex("^[A-Za-z0-9_-]+$", var.name))
        error_message = "Use one or more ASCII letters, digits, hyphens or underscores."
    }
}

variable "container_insights" {
    description = "Collect cluster telemetry with Container Insights."
    type        = bool
    default     = true
}

variable "capacity_providers" {
    description = "Complete list of capacity providers associated with this cluster."
    type        = list(string)
    default     = ["FARGATE", "FARGATE_SPOT"]
}

variable "default_capacity_provider_strategy" {
    description = "Allocation for tasks launched without an explicit placement choice."
    type = list(object({
        capacity_provider = string
        weight            = number
        base              = optional(number, 0)
    }))
    default = [{
        capacity_provider = "FARGATE"
        weight            = 1
        base              = 1
    }]
}

variable "enable_execute_command_logging" {
    description = "Send ECS Exec session logs to a dedicated group. Services enable Exec separately."
    type        = bool
    default     = false
}

variable "log_retention_in_days" {
    description = "Days to retain CloudWatch logs. Zero retains them indefinitely."
    type        = number
    default     = 30

    validation {
        condition = contains([
            0, 1, 3, 5, 7, 14, 30, 60, 90, 120, 150, 180, 365,
            400, 545, 731, 1096, 1827, 2192, 2557, 2922, 3288, 3653,
        ], var.log_retention_in_days)
        error_message = "Choose a supported CloudWatch retention period or zero for indefinite retention."
    }
}

variable "kms_key_id" {
    description = "Optional KMS key for the CloudWatch log group."
    type        = string
    default     = null
}

variable "tags" {
    description = "Tags applied to the resources that support them."
    type        = map(string)
    default     = {}
}
