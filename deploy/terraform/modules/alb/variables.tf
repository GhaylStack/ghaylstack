variable "name" {
    description = "Load balancer name and Name tag."
    type        = string

    validation {
        condition     = can(regex("^[A-Za-z0-9-]+$", var.name))
        error_message = "Use a nonempty name containing only ASCII letters, digits or hyphens."
    }
}

variable "subnet_ids" {
    description = "Subnets in which to place the load balancer. Supply at least two."
    type        = list(string)

    validation {
        condition     = length(var.subnet_ids) >= 2
        error_message = "Supply at least two subnet IDs."
    }
}

variable "security_group_id" {
    description = "The single security group attached to the load balancer."
    type        = string
}

variable "internal" {
    description = "Use a private load balancer."
    type        = bool
    default     = false
}

variable "enable_deletion_protection" {
    description = "Protect the load balancer against deletion."
    type        = bool
    default     = false
}

variable "enable_http2" {
    description = "Allow HTTP/2 connections to the load balancer."
    type        = bool
    default     = true
}

variable "idle_timeout" {
    description = "Idle connection timeout in seconds."
    type        = number
    default     = 60

    validation {
        condition     = var.idle_timeout >= 1 && var.idle_timeout <= 4000
        error_message = "Use an idle timeout between 1 and 4000 seconds."
    }
}

variable "drop_invalid_header_fields" {
    description = "Discard request headers whose field names are invalid."
    type        = bool
    default     = true
}

variable "desync_mitigation_mode" {
    description = "How the load balancer handles potentially ambiguous HTTP requests."
    type        = string
    default     = "defensive"

    validation {
        condition     = contains(["monitor", "defensive", "strictest"], var.desync_mitigation_mode)
        error_message = "Set desync_mitigation_mode to monitor, defensive or strictest."
    }
}

variable "preserve_host_header" {
    description = "Forward the original Host header to targets."
    type        = bool
    default     = false
}

variable "xff_header_processing_mode" {
    description = "Processing mode for the X-Forwarded-For request header."
    type        = string
    default     = "append"

    validation {
        condition     = contains(["append", "preserve", "remove"], var.xff_header_processing_mode)
        error_message = "Set xff_header_processing_mode to append, preserve or remove."
    }
}

variable "enable_https" {
    description = "Create the TLS listener and redirect HTTP traffic to it."
    type        = bool
    default     = false
}

variable "certificate_arn" {
    description = "Primary certificate for the HTTPS listener. Supply it when enabling HTTPS."
    type        = string
    default     = null
}

variable "additional_certificate_arns" {
    description = "Additional listener certificates. Repeated ARNs share a single attachment."
    type        = list(string)
    default     = []
}

variable "ssl_policy" {
    description = "TLS policy for connections to the HTTPS listener."
    type        = string
    default     = "ELBSecurityPolicy-TLS13-1-2-2021-06"

    validation {
        condition = contains([
            "ELBSecurityPolicy-TLS13-1-2-2021-06",
            "ELBSecurityPolicy-TLS13-1-3-2021-06",
            "ELBSecurityPolicy-TLS13-1-2-Ext1-2021-06",
            "ELBSecurityPolicy-TLS13-1-2-Ext2-2021-06",
            "ELBSecurityPolicy-FS-1-2-Res-2020-10",
            "ELBSecurityPolicy-FS-1-2-2019-08"
        ], var.ssl_policy)
        error_message = "Choose a supported load balancer TLS policy."
    }
}

variable "access_logs_bucket" {
    description = "Destination bucket for access logs. Null omits access logging."
    type        = string
    default     = null
}

variable "access_logs_prefix" {
    description = "Object prefix for load balancer access logs."
    type        = string
    default     = "alb-logs"
}

variable "connection_logs_bucket" {
    description = "Destination bucket for connection logs. Null omits connection logging."
    type        = string
    default     = null
}

variable "connection_logs_prefix" {
    description = "Object prefix for load balancer connection logs."
    type        = string
    default     = "alb-connection-logs"
}

variable "tags" {
    description = "Tags for the load balancer and its listeners."
    type        = map(string)
    default     = {}
}
