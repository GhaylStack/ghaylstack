variable "name" {
    description = "Prefix for network resources and flow log destinations."
    type        = string

    validation {
        condition     = can(regex("^[a-z0-9-]+$", var.name))
        error_message = "Use at least one lowercase letter, digit or hyphen for the network name."
    }
}

variable "cidr_block" {
    description = "Address range for the VPC."
    type        = string

    validation {
        condition     = can(cidrhost(var.cidr_block, 0))
        error_message = "The VPC address range must be a valid CIDR block."
    }
}

variable "public_subnets" {
    description = "Public ranges and availability zones by subnet key. Shared NAT uses the first key in lexical order."
    type = map(object({
        cidr_block = string
        az         = string
    }))

    validation {
        condition     = length(var.public_subnets) >= 1
        error_message = "Define at least one public subnet."
    }
}

variable "private_subnets" {
    description = "Private ranges and availability zones. Each key must match a public subnet when using distributed NAT."
    type = map(object({
        cidr_block = string
        az         = string
    }))

    validation {
        condition     = length(var.private_subnets) >= 1
        error_message = "Define at least one private subnet."
    }
}

variable "tags" {
    description = "Tags shared across network resources. Computed Name and Type values take precedence."
    type        = map(string)
    default     = {}
}

variable "enable_nat_gateway" {
    description = "Allocate public NAT gateways and add default routes for private subnets."
    type        = bool
    default     = true
}

variable "single_nat_gateway" {
    description = "Share one gateway and one private route table when NAT is enabled."
    type        = bool
    default     = false
}

variable "enable_s3_endpoint" {
    description = "Add S3 gateway routes to every route table managed here."
    type        = bool
    default     = true
}

variable "enable_ecr_endpoints" {
    description = "Provide private access to the ECR API and container registry."
    type        = bool
    default     = false
}

variable "enable_logs_endpoint" {
    description = "Create a private CloudWatch Logs endpoint."
    type        = bool
    default     = false
}

variable "enable_secretsmanager_endpoint" {
    description = "Create a private Secrets Manager endpoint."
    type        = bool
    default     = false
}

variable "enable_flow_logs" {
    description = "Publish VPC flow records for both accepted and rejected traffic."
    type        = bool
    default     = false
}

variable "kms_key_id" {
    description = "Optional KMS key for the flow log group."
    type        = string
    default     = null
}

variable "flow_logs_retention_days" {
    description = "CloudWatch retention for flow records in days. Zero keeps records indefinitely."
    type        = number
    default     = 14

    validation {
        condition = contains([
            0, 1, 3, 5, 7, 14, 30, 60, 90, 120, 150, 180, 365, 400,
            545, 731, 1096, 1827, 2192, 2557, 2922, 3288, 3653
        ], var.flow_logs_retention_days)
        error_message = "Choose a supported log retention period or zero."
    }
}
