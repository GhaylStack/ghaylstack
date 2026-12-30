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
        condition     = length(var.subnet_ids) >= 2
        error_message = "Provide at least two subnets."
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

variable "db_name" {
    description = "Initial PostgreSQL database name."
    type        = string

    validation {
        condition     = can(regex("^[A-Za-z][A-Za-z0-9_]*$", var.db_name))
        error_message = "Start with an ASCII letter and use only letters, digits or underscores."
    }
}

variable "username" {
    description = "Master user for the database instance."
    type        = string
    sensitive   = true

    validation {
        condition     = can(regex("^[A-Za-z][A-Za-z0-9_]*$", var.username))
        error_message = "Start with an ASCII letter and use only letters, digits or underscores."
    }
}

variable "password" {
    description = "Initial master password for self-managed credentials. Subsequent changes are ignored."
    type        = string
    default     = null
    sensitive   = true
}

variable "manage_master_user_password" {
    description = "Have RDS manage the master password and expose the secret ARN."
    type        = bool
    default     = false
}

variable "engine_version" {
    description = "PostgreSQL engine version."
    type        = string
    default     = "18.7"
}

variable "instance_class" {
    description = "RDS instance size."
    type        = string
    default     = "db.t4g.micro"
}

variable "allocated_storage" {
    description = "Initial storage capacity in GiB."
    type        = number
    default     = 20

    validation {
        condition     = var.allocated_storage >= 20
        error_message = "Allocate at least 20 GiB."
    }
}

variable "max_allocated_storage" {
    description = "Storage autoscaling limit in GiB."
    type        = number
    default     = 100
}

variable "storage_type" {
    description = "Volume type for the instance."
    type        = string
    default     = "gp3"

    validation {
        condition     = contains(["gp2", "gp3", "io1", "io2"], var.storage_type)
        error_message = "Choose gp2, gp3, io1 or io2."
    }
}

variable "iops" {
    description = "Provisioned IOPS for io1 or io2 storage."
    type        = number
    default     = null
}

variable "kms_key_id" {
    description = "Existing key used for encrypted database storage."
    type        = string
    default     = null
}

variable "backup_retention_period" {
    description = "Days to keep automated backups. Zero disables automated backups."
    type        = number
    default     = 7

    validation {
        condition     = var.backup_retention_period >= 0 && var.backup_retention_period <= 35
        error_message = "Choose a backup retention period from 0 to 35 days."
    }
}

variable "backup_window" {
    description = "Daily backup window in UTC."
    type        = string
    default     = "03:00-04:00"
}

variable "maintenance_window" {
    description = "Weekly maintenance window in UTC."
    type        = string
    default     = "sun:05:00-sun:06:00"
}

variable "skip_final_snapshot" {
    description = "Skip creation of a final snapshot when deleting the service."
    type        = bool
    default     = false
}

variable "final_snapshot_identifier" {
    description = "Optional final snapshot name. Null or empty uses the instance name and a fixed suffix."
    type        = string
    default     = null
}

variable "delete_automated_backups" {
    description = "Remove automated backups when deleting the instance."
    type        = bool
    default     = true
}

variable "multi_az" {
    description = "Request a standby in a second availability zone."
    type        = bool
    default     = false
}

variable "performance_insights_enabled" {
    description = "Enable database performance insights."
    type        = bool
    default     = true
}

variable "performance_insights_retention_period" {
    description = "Performance data retention in days when insights are enabled."
    type        = number
    default     = 7

    validation {
        condition     = contains([7, 731], var.performance_insights_retention_period)
        error_message = "Set performance data retention to 7 or 731 days."
    }
}

variable "monitoring_interval" {
    description = "Enhanced monitoring interval in seconds. Zero disables the monitoring role."
    type        = number
    default     = 0

    validation {
        condition     = contains([0, 1, 5, 10, 15, 30, 60], var.monitoring_interval)
        error_message = "Choose 0, 1, 5, 10, 15, 30 or 60 seconds."
    }
}

variable "auto_minor_version_upgrade" {
    description = "Allow automatic minor engine upgrades."
    type        = bool
    default     = true
}

variable "allow_major_version_upgrade" {
    description = "Permit an explicit change to a different PostgreSQL major version."
    type        = bool
    default     = false
}

variable "apply_immediately" {
    description = "Request pending changes immediately, which can interrupt client connections."
    type        = bool
    default     = false
}

variable "iam_database_authentication_enabled" {
    description = "Enable IAM database authentication independently of password management."
    type        = bool
    default     = false
}

variable "cloudwatch_log_exports" {
    description = "PostgreSQL log streams exported to CloudWatch."
    type        = list(string)
    default     = ["postgresql"]

    validation {
        condition     = alltrue([for stream in var.cloudwatch_log_exports : contains(["postgresql", "upgrade"], stream)])
        error_message = "Each log stream must be postgresql or upgrade."
    }
}

variable "deletion_protection" {
    description = "Require deletion protection to be disabled before the instance can be removed."
    type        = bool
    default     = false
}

variable "create_parameter_group" {
    description = "Attach a custom parameter group derived from the engine major version."
    type        = bool
    default     = false
}

variable "parameters" {
    description = "Database parameters to include in the custom group."
    type        = list(object({
        name         = string
        value        = string
        apply_method = optional(string, "immediate")
    }))
    default     = []
}

variable "tags" {
    description = "Tags shared by the resources in this module."
    type        = map(string)
    default     = {}
}
