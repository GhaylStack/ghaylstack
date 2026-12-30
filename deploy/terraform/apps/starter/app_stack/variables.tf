# Deployment identity

variable "environment" {
    description = "Deployment stage used in resource names, default tags and data retention decisions."
    type        = string

    validation {
        condition     = contains(["dev", "staging", "prod"], var.environment)
        error_message = "Select dev, staging or prod."
    }
}

variable "region" {
    description = "AWS region for the application resources."
    type        = string

    validation {
        condition     = can(regex("^[a-z]{2}-[a-z]+-[0-9]$", var.region))
        error_message = "Use a region with two lowercase letters, a lowercase place name and a single digit separated by hyphens."
    }
}

variable "owner" {
    description = "Value of the Owner tag. A null value omits the tag."
    type        = string
    default     = null
}

# VPC and private service access

variable "vpc_cidr_block" {
    description = "IPv4 address range for the VPC and its database and cache clients."
    type        = string

    validation {
        condition     = can(cidrnetmask(var.vpc_cidr_block))
        error_message = "Provide an IPv4 network in CIDR notation."
    }
}

variable "public_subnets" {
    description = "Public subnet ranges and availability zones by stable subnet key."
    type = map(object({
        cidr_block = string
        az         = string
    }))
}

variable "private_subnets" {
    description = "Workload subnet ranges and availability zones by stable subnet key."
    type = map(object({
        cidr_block = string
        az         = string
    }))
}

variable "enable_nat_gateway" {
    description = "Provision outbound NAT for private subnets."
    type        = bool
    default     = true
}

variable "single_nat_gateway" {
    description = "Share one NAT gateway when outbound NAT is enabled."
    type        = bool
    default     = true
}

variable "enable_s3_endpoint" {
    description = "Provide a VPC endpoint for S3."
    type        = bool
    default     = true
}

variable "enable_ecr_endpoints" {
    description = "Provide private access to ECR through VPC endpoints."
    type        = bool
    default     = true
}

variable "enable_logs_endpoint" {
    description = "Provide a VPC endpoint for CloudWatch Logs."
    type        = bool
    default     = true
}

variable "enable_secretsmanager_endpoint" {
    description = "Provide a VPC endpoint for Secrets Manager."
    type        = bool
    default     = false
}

variable "enable_flow_logs" {
    description = "Record network traffic metadata for the VPC."
    type        = bool
    default     = false
}

variable "flow_logs_retention_days" {
    description = "Number of days to retain VPC flow logs."
    type        = number
    default     = 14
}

# API entry points

variable "domain_name" {
    description = "API hostname without a scheme, used for public links when HTTPS is enabled."
    type        = string
    default     = null
}

variable "enable_https" {
    description = "Route API requests through the HTTPS listener on the load balancer."
    type        = bool
    default     = false
}

variable "acm_certificate_arn" {
    description = "Regional certificate attached to the HTTPS listener."
    type        = string
    default     = null
}

variable "ssl_policy" {
    description = "TLS security policy for the HTTPS listener."
    type        = string
    default     = "ELBSecurityPolicy-TLS13-1-2-2021-06"
}

variable "alb_enable_deletion_protection" {
    description = "Require deletion protection on the application load balancer."
    type        = bool
    default     = false
}

variable "alb_idle_timeout" {
    description = "Load balancer idle connection timeout in seconds."
    type        = number
    default     = 60
}

variable "alb_access_logs_bucket" {
    description = "Destination bucket for load balancer access logs."
    type        = string
    default     = null
}

variable "alb_access_logs_prefix" {
    description = "Object key prefix for load balancer access logs."
    type        = string
    default     = "alb-logs"
}

variable "enable_api_cloudfront" {
    description = "Create the API distribution with an HTTP connection to the load balancer."
    type        = bool
    default     = false
}

variable "enable_waf" {
    description = "Associate a regional web ACL with the load balancer."
    type        = bool
    default     = true
}

variable "waf_rate_limit" {
    description = "Request threshold used by the web ACL rate rule."
    type        = number
    default     = 2000
}

variable "waf_enable_sqli_rule_set" {
    description = "Include the managed SQL injection rules."
    type        = bool
    default     = true
}

variable "waf_enable_ip_reputation_rule_set" {
    description = "Include the managed IP reputation rules."
    type        = bool
    default     = true
}

variable "waf_enable_anonymous_ip_rule_set" {
    description = "Include the managed anonymous IP rules."
    type        = bool
    default     = false
}

variable "waf_enable_linux_rule_set" {
    description = "Include the managed Linux rules."
    type        = bool
    default     = true
}

variable "waf_enable_logging" {
    description = "Record web ACL activity when the ACL is enabled."
    type        = bool
    default     = true
}

# Object storage for the API

variable "app_s3_bucket_name" {
    description = "Bucket for application objects."
    type        = string

    validation {
        condition     = can(regex("^[a-z0-9][a-z0-9.-]*[a-z0-9]$", var.app_s3_bucket_name))
        error_message = "Use at least two lowercase letters or digits, with dots and hyphens allowed between the first and last characters."
    }
}

variable "app_s3_versioning_enabled" {
    description = "Retain previous versions of application objects."
    type        = bool
    default     = true
}

variable "app_s3_enable_public_read" {
    description = "Allow public reads within the configured object prefix."
    type        = bool
    default     = false
}

variable "app_s3_public_read_prefix" {
    description = "Object key prefix covered by public reads when enabled."
    type        = string
    default     = "public/"
}

variable "app_s3_enable_cloudfront" {
    description = "Serve application objects through CloudFront."
    type        = bool
    default     = true
}

variable "app_s3_cloudfront_price_class" {
    description = "CloudFront price class for application objects."
    type        = string
    default     = "PriceClass_100"
}

variable "app_s3_cloudfront_aliases" {
    description = "Alternate hostnames for the application object distribution."
    type        = list(string)
    default     = []
}

variable "app_s3_cloudfront_certificate_arn" {
    description = "Certificate for alternate hostnames on the application object distribution."
    type        = string
    default     = null
}

variable "app_s3_enable_intelligent_tiering" {
    description = "Enable intelligent tiering for application objects."
    type        = bool
    default     = false
}

variable "app_s3_lifecycle_rules" {
    description = "Expiration, storage transitions and incomplete upload limits by object prefix."
    type = list(object({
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
    default = []
}

# PostgreSQL

variable "db_name" {
    description = "Database targeted by both the API and the migration task."
    type        = string
}

variable "db_username" {
    description = "Master database user selected for this installation."
    type        = string
}

variable "db_manage_master_user_password" {
    description = "Use RDS password management and hand off the connection through Secrets Manager."
    type        = bool
    default     = false
}

variable "db_password" {
    description = "Master password supplied privately when RDS password management is disabled."
    type        = string
    sensitive   = true
    default     = null
}

variable "db_instance_class" {
    description = "Compute class of the PostgreSQL instance."
    type        = string
    default     = "db.t4g.micro"
}

variable "db_allocated_storage" {
    description = "Initial database volume size in GiB."
    type        = number
    default     = 20
}

variable "db_max_allocated_storage" {
    description = "Upper bound for database storage autoscaling in GiB."
    type        = number
    default     = 100
}

variable "db_storage_type" {
    description = "RDS storage class for the database volume."
    type        = string
    default     = "gp3"
}

variable "db_engine_version" {
    description = "PostgreSQL version requested for RDS."
    type        = string
    default     = "18.7"
}

variable "db_multi_az" {
    description = "Request a Multi-AZ database deployment."
    type        = bool
    default     = false
}

variable "db_backup_retention_period" {
    description = "Automated database backup retention in days."
    type        = number
    default     = 7
}

variable "db_deletion_protection" {
    description = "Require deletion protection on the RDS instance."
    type        = bool
    default     = false
}

variable "db_enable_performance_insights" {
    description = "Collect database Performance Insights."
    type        = bool
    default     = false
}

variable "db_enable_enhanced_monitoring" {
    description = "Collect operating system metrics from the database host."
    type        = bool
    default     = false
}

variable "db_monitoring_interval" {
    description = "Sampling interval in seconds when enhanced monitoring is enabled."
    type        = number
    default     = 60
}

variable "db_create_parameter_group" {
    description = "Create a custom database parameter group."
    type        = bool
    default     = false
}

variable "db_parameters" {
    description = "Settings and application timing for the custom database parameter group."
    type = list(object({
        name         = string
        value        = string
        apply_method = optional(string, "immediate")
    }))
    default = []
}

# Shared cache

variable "redis_engine" {
    description = "ElastiCache engine."
    type        = string
    default     = "valkey"
}

variable "redis_engine_version" {
    description = "Engine version requested for the replication group."
    type        = string
    default     = "9.1"
}

variable "redis_node_type" {
    description = "Node class used by the replication group."
    type        = string
    default     = "cache.t4g.micro"
}

variable "redis_num_cache_clusters" {
    description = "Number of cache clusters in the replication group."
    type        = number
    default     = 1
}

variable "redis_automatic_failover_enabled" {
    description = "Enable automatic failover for the replication group."
    type        = bool
    default     = false
}

variable "redis_transit_encryption_enabled" {
    description = "Encrypt cache traffic in transit."
    type        = bool
    default     = true
}

variable "redis_key_prefix" {
    description = "Optional cache namespace shared by both workloads. Empty leaves the application default in effect."
    type        = string
    default     = ""

    validation {
        condition     = can(regex("^[^[:space:]{}]*$", var.redis_key_prefix))
        error_message = "The cache key prefix must exclude whitespace and braces."
    }
}

# ECS workload settings

variable "enable_container_insights" {
    description = "Collect Container Insights for the ECS cluster."
    type        = bool
    default     = true
}

variable "container_registry" {
    description = "Registry and namespace shared by the API and migration images."
    type        = string
    default     = "ghcr.io/ghaylstack"
}

variable "container_image_tag" {
    description = "Release identifier applied to both workload images."
    type        = string

    validation {
        condition     = !contains(["", "latest", "dev", "staging", "prod", "main", "master"], var.container_image_tag)
        error_message = "Supply a nonempty image tag other than latest, dev, staging, prod, main or master."
    }
}

variable "hangfire_username" {
    description = "Login name displayed for the Hangfire dashboard."
    type        = string
    default     = "admin"
}

variable "api_image_name" {
    description = "API repository name below the shared registry namespace."
    type        = string
    default     = "ghaylstack-api"
}

variable "api_container_port" {
    description = "API port used by the load balancer and the local TCP probe."
    type        = number
    default     = 8080
}

variable "api_cpu" {
    description = "CPU units assigned to one API task."
    type        = string
    default     = "256"
}

variable "api_memory" {
    description = "Memory in MiB assigned to one API task."
    type        = string
    default     = "512"
}

variable "api_desired_count" {
    description = "Requested number of API tasks."
    type        = number
    default     = 1
}

variable "api_health_check_healthy_threshold" {
    description = "Consecutive successful probes needed for a healthy API target."
    type        = number
    default     = 2
}

variable "api_deregistration_delay" {
    description = "Seconds allowed for API requests to drain during deregistration."
    type        = number
    default     = 30
}

variable "api_enable_circuit_breaker" {
    description = "Enable the ECS deployment circuit breaker for the API."
    type        = bool
    default     = true
}

variable "api_use_fargate_spot" {
    description = "Allow the API service to use Fargate Spot."
    type        = bool
    default     = false
}

variable "api_enable_autoscaling" {
    description = "Enable task count autoscaling for the API service."
    type        = bool
    default     = false
}

variable "api_autoscaling_min_capacity" {
    description = "Minimum API task count under autoscaling."
    type        = number
    default     = 1
}

variable "api_autoscaling_max_capacity" {
    description = "Maximum API task count under autoscaling."
    type        = number
    default     = 10
}

variable "api_autoscaling_cpu_target" {
    description = "Target CPU utilization percentage for API autoscaling."
    type        = number
    default     = 70
}

variable "api_extra_environment_variables" {
    description = "Additional API task settings. These take precedence over generated environment values."
    type        = map(string)
    default     = {}
}

variable "api_extra_cors_origins" {
    description = "Additional origins for API and object storage requests. Frontend links use only configured sites."
    type        = list(string)
    default     = []
}

# The migration task runs separately from the API service.

variable "enable_migrator" {
    description = "Register a task definition for on-demand database migrations."
    type        = bool
    default     = true
}

variable "migrator_image_name" {
    description = "Migration repository name below the shared registry namespace."
    type        = string
    default     = "ghaylstack-db-migrator"
}

variable "migrator_command" {
    description = "Argument list used when the migration task is launched."
    type        = list(string)
    default     = ["apply"]
}

variable "migrator_cpu" {
    description = "CPU units assigned to the migration task."
    type        = number
    default     = 512
}

variable "migrator_memory" {
    description = "Memory in MiB assigned to the migration task."
    type        = number
    default     = 1024
}

variable "seed_default_admin_password" {
    description = "Optional administrator seed value supplied only to the migration task."
    type        = string
    sensitive   = true
    default     = null
}

variable "seed_demo_password" {
    description = "Optional demo seed value supplied only to the migration task."
    type        = string
    sensitive   = true
    default     = null
}

variable "migrator_extra_environment_variables" {
    description = "Additional migration settings. These take precedence over generated environment values."
    type        = map(string)
    default     = {}
}

# Public client settings

variable "frontend_default_tenant" {
    description = "Initial tenant in both client configurations."
    type        = string
    default     = "root"
}

variable "frontend_default_language" {
    description = "Initial language in both client configurations."
    type        = string
    default     = "en-US"
}

variable "frontend_cloudfront_price_class" {
    description = "Price class shared by the frontend and API distributions."
    type        = string
    default     = "PriceClass_100"
}

variable "frontend_response_headers_policy_id" {
    description = "Response headers policy for both frontend distributions."
    type        = string
    default     = null
}

variable "enable_dashboard_site" {
    description = "Provision the tenant dashboard bucket and distribution."
    type        = bool
    default     = true
}

variable "dashboard_s3_bucket_name" {
    description = "Bucket name for tenant dashboard files."
    type        = string
    default     = null
}

variable "dashboard_cloudfront_aliases" {
    description = "Alternate hostnames for the dashboard distribution."
    type        = list(string)
    default     = []
}

variable "dashboard_cloudfront_certificate_arn" {
    description = "Certificate for the dashboard distribution aliases."
    type        = string
    default     = null
}

variable "dashboard_demo_mode" {
    description = "Expose the demo mode flag in the tenant dashboard runtime configuration."
    type        = bool
    default     = false
}

variable "dashboard_url" {
    description = "Externally hosted dashboard origin when this stack does not provision its site."
    type        = string
    default     = null
}

variable "enable_admin_site" {
    description = "Provision the operator site bucket and distribution."
    type        = bool
    default     = true
}

variable "admin_s3_bucket_name" {
    description = "Bucket name for operator site files."
    type        = string
    default     = null
}

variable "admin_cloudfront_aliases" {
    description = "Alternate hostnames for the operator distribution."
    type        = list(string)
    default     = []
}

variable "admin_cloudfront_certificate_arn" {
    description = "Certificate for the operator distribution aliases."
    type        = string
    default     = null
}

variable "admin_url" {
    description = "Externally hosted operator origin when this stack does not provision its site."
    type        = string
    default     = null
}

# Alert delivery

variable "enable_alarms" {
    description = "Create CloudWatch alarms for the application stack."
    type        = bool
    default     = false
}

variable "alarm_email_addresses" {
    description = "Recipients for alarm email subscriptions."
    type        = list(string)
    default     = []
}
