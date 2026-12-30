variable "name" {
    description = "Task family and container name for the one-shot migrator."
    type        = string

    validation {
        condition     = can(regex("^[A-Za-z0-9_-]+$", var.name))
        error_message = "Use one or more ASCII letters, digits, hyphens or underscores."
    }
}

variable "region" {
    description = "Region that receives the container log stream."
    type        = string
}

variable "vpc_id" {
    description = "VPC that owns the workload security group."
    type        = string
}

variable "container_image" {
    description = "Container image reference, including the desired tag or digest."
    type        = string

    validation {
        condition     = length(var.container_image) > 0
        error_message = "Provide a nonempty container image reference."
    }
}

variable "cpu" {
    description = "CPU units allocated to each task."
    type        = number
    default     = 512
}

variable "memory" {
    description = "Memory in MiB allocated to each task."
    type        = number
    default     = 1024
}

variable "cpu_architecture" {
    description = "Processor architecture of the Linux image."
    type        = string
    default     = "X86_64"

    validation {
        condition     = contains(["X86_64", "ARM64"], var.cpu_architecture)
        error_message = "Choose X86_64 or ARM64 for this image."
    }
}

variable "command" {
    description = "Command and arguments in execution order. An empty list is passed through."
    type        = list(string)
    default     = []
}

variable "environment_variables" {
    description = "Plaintext container settings. Supply sensitive settings through secrets."
    type        = map(string)
    default     = {}
}

variable "secrets" {
    description = "Ordered environment names and Secrets Manager references for injection by ECS."
    type = list(object({
        name      = string
        valueFrom = string
    }))
    default = []
}

variable "task_role_arn" {
    description = "Optional role assumed by application code inside the task."
    type        = string
    default     = null
}

variable "readonly_root_filesystem" {
    description = "Mount the container root filesystem read-only."
    type        = bool
    default     = false
}

variable "log_retention_in_days" {
    description = "Days to retain CloudWatch logs. Zero retains them indefinitely."
    type        = number
    default     = 30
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
