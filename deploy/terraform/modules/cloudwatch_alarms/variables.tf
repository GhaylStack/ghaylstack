variable "name" {
    description = "Prefix for the notification topic and alarms with a single monitored resource."
    type        = string

    validation {
        condition     = can(regex("^[A-Za-z0-9-]+$", var.name))
        error_message = "Use one or more ASCII letters, digits or hyphens."
    }
}

variable "alarm_email_addresses" {
    description = "Email recipients for alarms and recoveries. Exact duplicates share a subscription."
    type        = list(string)
    default     = []
}

variable "kms_key_id" {
    description = "Optional KMS key for messages stored by the SNS topic."
    type        = string
    default     = null
}

variable "ecs_services" {
    description = "Cluster and service dimensions keyed by stable alarm name prefixes."
    type = map(object({
        cluster_name = string
        service_name = string
    }))
    default = {}
}

variable "ecs_cpu_threshold" {
    description = "Upper limit for average service CPU utilization in percent."
    type        = number
    default     = 85
}

variable "ecs_memory_threshold" {
    description = "Upper limit for average service memory utilization in percent."
    type        = number
    default     = 85
}

variable "rds_instance_identifier" {
    description = "Database instance to monitor. Null disables the RDS alarms."
    type        = string
    default     = null
}

variable "rds_cpu_threshold" {
    description = "Upper limit for average database CPU utilization in percent."
    type        = number
    default     = 80
}

variable "rds_free_storage_threshold_gb" {
    description = "Lower limit for free storage in GiB, converted to bytes for CloudWatch."
    type        = number
    default     = 5
}

variable "rds_connections_threshold" {
    description = "Upper limit for the average number of database connections."
    type        = number
    default     = 100
}

variable "rds_read_latency_threshold_ms" {
    description = "Upper limit for average read latency in milliseconds."
    type        = number
    default     = 20
}

variable "redis_replication_group_id" {
    description = "Replication group to monitor. Null disables the cache alarms."
    type        = string
    default     = null
}

variable "redis_cpu_threshold" {
    description = "Upper limit for average cache engine CPU utilization in percent."
    type        = number
    default     = 75
}

variable "redis_memory_threshold" {
    description = "Upper limit for average cache database memory usage in percent."
    type        = number
    default     = 80
}

variable "redis_evictions_threshold" {
    description = "Upper limit for total cache evictions in five minutes."
    type        = number
    default     = 100
}

variable "alb_arn_suffix" {
    description = "Load balancer metric dimension. Null disables the three load balancer alarms."
    type        = string
    default     = null
}

variable "alb_5xx_threshold" {
    description = "Upper limit for 5xx responses from the load balancer in five minutes."
    type        = number
    default     = 10
}

variable "alb_target_5xx_threshold" {
    description = "Upper limit for 5xx responses from backend targets in five minutes."
    type        = number
    default     = 25
}

variable "alb_response_time_threshold" {
    description = "Upper limit for average target response time in seconds."
    type        = number
    default     = 2
}

variable "alb_target_group_arns" {
    description = "Target group ARN suffixes keyed by stable alarm prefixes. Also supply alb_arn_suffix."
    type = map(object({
        target_group_arn_suffix = string
    }))
    default = {}
}

variable "tags" {
    description = "Tags applied to the resources that support them."
    type        = map(string)
    default     = {}
}
