variable "name" {
    description = "Service, task family and container name. Used as a prefix for related resources."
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

variable "cluster_arn" {
    description = "Cluster that runs the service and identifies its scaling target."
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

variable "container_port" {
    description = "TCP port exposed to the VPC and registered with the target group."
    type        = number

    validation {
        condition     = var.container_port > 0 && var.container_port <= 65535
        error_message = "Set container_port above zero and at most 65535."
    }
}

variable "cpu" {
    description = "Fargate CPU units for one task, supplied as a string."
    type        = string

    validation {
        condition     = contains(["256", "512", "1024", "2048", "4096", "8192", "16384"], var.cpu)
        error_message = "Choose a supported Fargate CPU allocation between 256 and 16384 units."
    }
}

variable "memory" {
    description = "Fargate memory allocation for one task, supplied as a string."
    type        = string
}

variable "vpc_id" {
    description = "VPC that owns the workload security group."
    type        = string
}

variable "vpc_cidr_block" {
    description = "IPv4 address range permitted to connect to the container port."
    type        = string
}

variable "subnet_ids" {
    description = "Subnets available to the task network interfaces."
    type        = list(string)

    validation {
        condition     = length(var.subnet_ids) >= 1
        error_message = "Provide at least one subnet for service tasks."
    }
}

variable "listener_arn" {
    description = "Existing application load balancer listener that receives the forwarding rule."
    type        = string
}

variable "listener_rule_priority" {
    description = "Rule priority on the listener. Smaller numbers are evaluated first."
    type        = number

    validation {
        condition     = var.listener_rule_priority >= 1 && var.listener_rule_priority <= 50000
        error_message = "Set listener_rule_priority between 1 and 50000 inclusive."
    }
}

variable "desired_count" {
    description = "Initial task count. Later changes are managed outside this resource."
    type        = number
    default     = 1

    validation {
        condition     = var.desired_count >= 0
        error_message = "Set desired_count to at least 0."
    }
}

variable "assign_public_ip" {
    description = "Assign a public IP address to each task network interface."
    type        = bool
    default     = false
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

variable "enable_execute_command" {
    description = "Allow ECS Exec sessions on service tasks."
    type        = bool
    default     = false
}

variable "use_capacity_provider_strategy" {
    description = "Use the supplied allocation strategy in place of the Fargate launch type."
    type        = bool
    default     = false
}

variable "use_fargate_spot" {
    description = "Run exclusively on Fargate Spot. This takes precedence over the supplied strategy."
    type        = bool
    default     = false
}

variable "capacity_provider_strategy" {
    description = "Provider allocations applied when strategy mode is selected and Spot is off."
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

variable "deployment_minimum_healthy_percent" {
    description = "Minimum healthy tasks during deployment as a percentage of desired count."
    type        = number
    default     = 100
}

variable "deployment_maximum_percent" {
    description = "Upper task limit during deployment as a percentage of desired count."
    type        = number
    default     = 200
}

variable "enable_circuit_breaker" {
    description = "Stop a deployment that cannot reach steady state."
    type        = bool
    default     = true
}

variable "enable_circuit_breaker_rollback" {
    description = "Roll back a failed deployment when the circuit breaker trips."
    type        = bool
    default     = true
}

variable "wait_for_steady_state" {
    description = "Wait for the ECS service to stabilize before reporting success."
    type        = bool
    default     = false
}

variable "path_patterns" {
    description = "Request paths that the listener forwards to this service."
    type        = list(string)
    default     = ["/*"]
}

variable "health_check_path" {
    description = "HTTP path probed by the load balancer."
    type        = string
    default     = "/"
}

variable "health_check_matcher" {
    description = "HTTP response codes that pass the load balancer probe."
    type        = string
    default     = "200-399"
}

variable "health_check_interval" {
    description = "Seconds between load balancer health checks."
    type        = number
    default     = 30
}

variable "health_check_timeout" {
    description = "Seconds the load balancer waits for a probe response."
    type        = number
    default     = 5
}

variable "health_check_healthy_threshold" {
    description = "Consecutive successful probes required for a healthy target."
    type        = number
    default     = 2
}

variable "health_check_unhealthy_threshold" {
    description = "Consecutive failed probes required for an unhealthy target."
    type        = number
    default     = 5
}

variable "health_check_grace_period_seconds" {
    description = "Seconds ECS allows a new task to start before acting on unhealthy reports."
    type        = number
    default     = 60
}

variable "deregistration_delay" {
    description = "Seconds allowed for connections to drain after a target is removed."
    type        = number
    default     = 30
}

variable "container_health_check" {
    description = "Optional probe run inside the container. Timing fields are in seconds."
    type = object({
        command      = list(string)
        interval     = optional(number, 30)
        timeout      = optional(number, 5)
        retries      = optional(number, 3)
        start_period = optional(number, 60)
    })
    default = null
}

variable "readonly_root_filesystem" {
    description = "Mount the container root filesystem read-only."
    type        = bool
    default     = false
}

variable "kms_key_id" {
    description = "Optional KMS key for the CloudWatch log group."
    type        = string
    default     = null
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

variable "enable_autoscaling" {
    description = "Register a scaling target and track CPU and memory utilization."
    type        = bool
    default     = false
}

variable "autoscaling_min_capacity" {
    description = "Minimum service task count for target tracking."
    type        = number
    default     = 1

    validation {
        condition     = var.autoscaling_min_capacity >= 1
        error_message = "Set autoscaling_min_capacity to at least 1."
    }
}

variable "autoscaling_max_capacity" {
    description = "Maximum service task count for target tracking."
    type        = number
    default     = 10

    validation {
        condition     = var.autoscaling_max_capacity >= 1
        error_message = "Set autoscaling_max_capacity to at least 1."
    }
}

variable "autoscaling_cpu_target" {
    description = "Target average CPU utilization as a percentage."
    type        = number
    default     = 70

    validation {
        condition     = var.autoscaling_cpu_target > 0 && var.autoscaling_cpu_target <= 100
        error_message = "Set autoscaling_cpu_target above zero and at most 100."
    }
}

variable "autoscaling_memory_target" {
    description = "Target average memory utilization as a percentage."
    type        = number
    default     = 80

    validation {
        condition     = var.autoscaling_memory_target > 0 && var.autoscaling_memory_target <= 100
        error_message = "Set autoscaling_memory_target above zero and at most 100."
    }
}

variable "autoscaling_requests_per_target" {
    description = "Requests per target for ALB tracking. A nonpositive value disables this metric."
    type        = number
    default     = 0
}

variable "autoscaling_scale_in_cooldown" {
    description = "Seconds to wait after a scale-in action."
    type        = number
    default     = 300
}

variable "autoscaling_scale_out_cooldown" {
    description = "Seconds to wait after a scale-out action."
    type        = number
    default     = 60
}

variable "alb_arn_suffix" {
    description = "Load balancer ARN suffix used to identify the request-count metric."
    type        = string
    default     = ""
}

variable "tags" {
    description = "Tags applied to the resources that support them."
    type        = map(string)
    default     = {}
}
