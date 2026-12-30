locals {
    port = 6379
}

resource "aws_elasticache_subnet_group" "this" {
    name       = "${var.name}-subnets"
    subnet_ids = var.subnet_ids
    tags       = merge(var.tags, { Name = "${var.name}-subnet-group" })
}

resource "aws_security_group" "this" {
    vpc_id      = var.vpc_id
    name        = "${var.name}-sg"
    description = "Security group for ElastiCache Redis ${var.name}"
    tags        = merge(var.tags, { Name = "${var.name}-redis-sg" })
}

# Security group IDs are stable keys. CIDR rules retain their list positions.
resource "aws_vpc_security_group_ingress_rule" "redis_sg" {
    for_each = toset(var.allowed_security_group_ids)

    security_group_id            = aws_security_group.this.id
    referenced_security_group_id = each.value
    ip_protocol                  = "tcp"
    from_port                    = local.port
    to_port                      = local.port
    description                  = "Redis access from allowed security group"
    tags                         = var.tags
}

resource "aws_vpc_security_group_ingress_rule" "redis_cidr" {
    count = length(var.allowed_cidr_blocks)

    security_group_id = aws_security_group.this.id
    cidr_ipv4         = var.allowed_cidr_blocks[count.index]
    ip_protocol       = "tcp"
    from_port         = local.port
    to_port           = local.port
    description       = "Redis access from allowed CIDR block"
    tags              = var.tags
}

resource "aws_vpc_security_group_egress_rule" "vpc" {
    security_group_id = aws_security_group.this.id
    cidr_ipv4         = var.vpc_cidr_block
    ip_protocol       = "-1"
    description       = "Allow outbound traffic within VPC only"
    tags              = var.tags
}

resource "aws_elasticache_parameter_group" "this" {
    count = var.create_parameter_group ? 1 : 0

    name   = "${var.name}-params"
    family = "${var.engine}${split(".", var.engine_version)[0]}"
    tags   = var.tags

    dynamic "parameter" {
        for_each = var.parameters
        content {
            name  = parameter.value.name
            value = parameter.value.value
        }
    }

    lifecycle {
        create_before_destroy = true
    }
}

resource "aws_cloudwatch_log_group" "slow_log" {
    count = var.enable_slow_log ? 1 : 0

    name              = "/aws/elasticache/${var.name}/slow-log"
    retention_in_days = var.log_retention_in_days
    kms_key_id        = var.kms_key_id
    tags              = var.tags
}

resource "aws_cloudwatch_log_group" "engine_log" {
    count = var.enable_engine_log ? 1 : 0

    name              = "/aws/elasticache/${var.name}/engine-log"
    retention_in_days = var.log_retention_in_days
    kms_key_id        = var.kms_key_id
    tags              = var.tags
}

locals {
    # Each counted group contributes either one destination or no entries.
    destinations = merge(
        { for group in aws_cloudwatch_log_group.slow_log : "slow-log" => group.name },
        { for group in aws_cloudwatch_log_group.engine_log : "engine-log" => group.name }
    )
}

resource "aws_elasticache_replication_group" "this" {
    replication_group_id = var.name
    description          = var.description == "" ? "Redis for ${var.name}" : var.description
    engine               = var.engine
    engine_version       = var.engine_version
    parameter_group_name = var.create_parameter_group ? aws_elasticache_parameter_group.this[0].name : null
    node_type            = var.node_type
    tags                 = var.tags

    num_cache_clusters         = var.num_cache_clusters
    automatic_failover_enabled = var.automatic_failover_enabled
    multi_az_enabled           = var.multi_az_enabled
    security_group_ids         = [aws_security_group.this.id]
    subnet_group_name          = aws_elasticache_subnet_group.this.name
    port                       = local.port

    at_rest_encryption_enabled = true
    kms_key_id                 = var.kms_key_id
    transit_encryption_enabled = var.transit_encryption_enabled
    auth_token                 = var.auth_token

    maintenance_window         = var.maintenance_window
    auto_minor_version_upgrade = var.auto_minor_version_upgrade
    apply_immediately          = var.apply_immediately
    snapshot_retention_limit   = var.snapshot_retention_limit
    snapshot_window            = var.snapshot_window
    final_snapshot_identifier  = var.skip_final_snapshot ? null : "${var.name}-final-snapshot"

    notification_topic_arn = var.notification_topic_arn

    dynamic "log_delivery_configuration" {
        for_each = local.destinations
        iterator = stream
        content {
            log_type         = stream.key
            destination      = stream.value
            destination_type = "cloudwatch-logs"
            log_format       = "json"
        }
    }

    # Token rotation is managed outside this resource's update cycle.
    lifecycle {
        ignore_changes = [auth_token]
    }
}
