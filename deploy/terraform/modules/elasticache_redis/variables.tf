variable "name" {
    description = "Stable identifier used to name the service and its network resources."
    type        = string

    validation {
        condition     = can(regex("^[a-z][a-z0-9-]*$", var.name))
        error_message = "Start with a lowercase letter and use only lowercase letters, digits or hyphens."
    }
}

variable "vpc_id" {
    description = "VPC containing the service security group."
    type        = string
}

variable "subnet_ids" {
    description = "Subnets for the private subnet group."
    type        = list(string)

    validation {
        condition     = length(var.subnet_ids) >= 1
        error_message = "Provide at least one subnet."
    }
}

variable "allowed_security_group_ids" {
    description = "Client security groups. Duplicate IDs share one ingress rule."
    type        = list(string)
    default     = []
}

variable "allowed_cidr_blocks" {
    description = "IPv4 client ranges. Each list position has a distinct ingress rule."
    type        = list(string)
    default     = []
}

variable "vpc_cidr_block" {
    description = "Destination range for the VPC egress rule."
    type        = string
}

variable "engine" {
    description = "Engine used by the replication group."
    type        = string
    default     = "valkey"

    validation {
        condition     = contains(["valkey", "redis"], var.engine)
        error_message = "Select valkey or redis."
    }
}

variable "engine_version" {
    description = "Engine version used by the group and its parameter family."
    type        = string
    default     = "9.1"
}

variable "node_type" {
    description = "Instance type of each node in the replication group."
    type        = string
    default     = "cache.t4g.micro"
}

variable "description" {
    description = "Replication group description. An empty string derives a label from the name."
    type        = string
    default     = ""
}

variable "num_cache_clusters" {
    description = "Total number of cache nodes, including the primary."
    type        = number
    default     = 1

    validation {
        condition     = var.num_cache_clusters >= 1 && var.num_cache_clusters <= 6
        error_message = "Choose from 1 to 6 cache nodes."
    }
}

variable "automatic_failover_enabled" {
    description = "Allow automatic promotion of a replica after primary failure."
    type        = bool
    default     = false
}

variable "multi_az_enabled" {
    description = "Request placement across multiple availability zones."
    type        = bool
    default     = false
}

variable "transit_encryption_enabled" {
    description = "Enable TLS for cache traffic. The connection output always requests SSL."
    type        = bool
    default     = true
}

variable "auth_token" {
    description = "Optional authentication token. Changes after creation are ignored."
    type        = string
    default     = null
    sensitive   = true
}

variable "kms_key_id" {
    description = "Existing encryption key for cache storage and selected log groups."
    type        = string
    default     = null
}

variable "auto_minor_version_upgrade" {
    description = "Allow automatic minor engine upgrades."
    type        = bool
    default     = true
}

variable "apply_immediately" {
    description = "Request pending changes immediately, which can interrupt client connections."
    type        = bool
    default     = false
}

variable "maintenance_window" {
    description = "Weekly maintenance window in UTC."
    type        = string
    default     = "sun:05:00-sun:06:00"
}

variable "snapshot_retention_limit" {
    description = "Days to keep automatic snapshots. Zero disables automatic snapshots."
    type        = number
    default     = 7

    validation {
        condition     = var.snapshot_retention_limit >= 0 && var.snapshot_retention_limit <= 35
        error_message = "Choose a snapshot retention limit from 0 to 35 days."
    }
}

variable "snapshot_window" {
    description = "Daily snapshot window in UTC."
    type        = string
    default     = "03:00-04:00"
}

variable "skip_final_snapshot" {
    description = "Skip creation of a final snapshot when deleting the service."
    type        = bool
    default     = false
}

variable "create_parameter_group" {
    description = "Attach a custom parameter group derived from the engine major version."
    type        = bool
    default     = false
}

variable "parameters" {
    description = "Cache settings for the custom parameter group."
    type        = list(object({
        name  = string
        value = string
    }))
    default     = []
}

variable "enable_slow_log" {
    description = "Deliver slow operations to a dedicated CloudWatch log group."
    type        = bool
    default     = false
}

variable "enable_engine_log" {
    description = "Deliver engine events to a dedicated CloudWatch log group."
    type        = bool
    default     = false
}

variable "log_retention_in_days" {
    description = "CloudWatch log retention in days. Zero keeps logs indefinitely."
    type        = number
    default     = 30

    validation {
        condition     = contains([
            0, 1, 3, 5, 7, 14, 30, 60, 90, 120, 150, 180, 365, 400, 545,
            731, 1096, 1827, 2192, 2557, 2922, 3288, 3653
        ], var.log_retention_in_days)
        error_message = "Choose a supported CloudWatch retention period in days."
    }
}

variable "notification_topic_arn" {
    description = "Optional SNS topic ARN for replication group notifications."
    type        = string
    default     = null
}

variable "tags" {
    description = "Tags shared by the resources in this module."
    type        = map(string)
    default     = {}
}
