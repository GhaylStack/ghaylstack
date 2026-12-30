locals {
    port = 5432
}

resource "aws_db_subnet_group" "this" {
    name       = "${var.name}-subnets"
    subnet_ids = var.subnet_ids
    tags       = merge(var.tags, { Name = "${var.name}-subnet-group" })
}

resource "aws_security_group" "this" {
    vpc_id      = var.vpc_id
    name        = "${var.name}-sg"
    description = "Security group for RDS PostgreSQL ${var.name}"
    tags        = merge(var.tags, { Name = "${var.name}-rds-sg" })
}

# Security group IDs are stable keys. CIDR rules retain their list positions.
resource "aws_vpc_security_group_ingress_rule" "postgres_sg" {
    for_each = toset(var.allowed_security_group_ids)

    security_group_id            = aws_security_group.this.id
    referenced_security_group_id = each.value
    ip_protocol                  = "tcp"
    from_port                    = local.port
    to_port                      = local.port
    description                  = "PostgreSQL access from allowed security group"
    tags                         = var.tags
}

resource "aws_vpc_security_group_ingress_rule" "postgres_cidr" {
    count = length(var.allowed_cidr_blocks)

    security_group_id = aws_security_group.this.id
    cidr_ipv4         = var.allowed_cidr_blocks[count.index]
    ip_protocol       = "tcp"
    from_port         = local.port
    to_port           = local.port
    description       = "PostgreSQL access from allowed CIDR block"
    tags              = var.tags
}

resource "aws_vpc_security_group_egress_rule" "vpc" {
    security_group_id = aws_security_group.this.id
    cidr_ipv4         = var.vpc_cidr_block
    ip_protocol       = "-1"
    description       = "Allow outbound traffic within VPC only"
    tags              = var.tags
}

resource "aws_db_parameter_group" "this" {
    count = var.create_parameter_group ? 1 : 0

    name   = "${var.name}-params"
    family = "postgres${split(".", var.engine_version)[0]}"
    tags   = var.tags

    dynamic "parameter" {
        for_each = var.parameters
        content {
            name         = parameter.value.name
            value        = parameter.value.value
            apply_method = parameter.value.apply_method
        }
    }

    lifecycle {
        create_before_destroy = true
    }
}

locals {
    enhanced_monitoring = var.monitoring_interval > 0
    final_snapshot_name = coalesce(var.final_snapshot_identifier, "${var.name}-final-snapshot")
}

resource "aws_iam_role" "rds_monitoring" {
    count = local.enhanced_monitoring ? 1 : 0

    name = "${var.name}-rds-monitoring"
    tags = var.tags
    assume_role_policy = jsonencode({
        Version = "2012-10-17"
        Statement = [{
            Effect    = "Allow"
            Principal = { Service = "monitoring.rds.amazonaws.com" }
            Action    = "sts:AssumeRole"
        }]
    })
}

resource "aws_iam_role_policy_attachment" "rds_monitoring" {
    count = local.enhanced_monitoring ? 1 : 0

    role       = aws_iam_role.rds_monitoring[0].name
    policy_arn = "arn:aws:iam::aws:policy/service-role/AmazonRDSEnhancedMonitoringRole"
}

resource "aws_db_instance" "this" {
    identifier           = var.name
    engine               = "postgres"
    engine_version       = var.engine_version
    instance_class       = var.instance_class
    parameter_group_name = var.create_parameter_group ? aws_db_parameter_group.this[0].name : null
    db_name              = var.db_name
    tags                 = var.tags

    username                            = var.username
    password                            = var.manage_master_user_password ? null : var.password
    manage_master_user_password         = var.manage_master_user_password
    iam_database_authentication_enabled = var.iam_database_authentication_enabled

    db_subnet_group_name   = aws_db_subnet_group.this.name
    vpc_security_group_ids = [aws_security_group.this.id]
    publicly_accessible    = false
    port                   = local.port
    multi_az               = var.multi_az

    storage_encrypted     = true
    kms_key_id            = var.kms_key_id
    storage_type          = var.storage_type
    allocated_storage     = var.allocated_storage
    max_allocated_storage = var.max_allocated_storage
    iops                  = contains(["io1", "io2"], var.storage_type) ? var.iops : null

    backup_window             = var.backup_window
    backup_retention_period   = var.backup_retention_period
    delete_automated_backups  = var.delete_automated_backups
    copy_tags_to_snapshot     = true
    skip_final_snapshot       = var.skip_final_snapshot
    final_snapshot_identifier = var.skip_final_snapshot ? null : local.final_snapshot_name
    deletion_protection       = var.deletion_protection

    maintenance_window          = var.maintenance_window
    apply_immediately           = var.apply_immediately
    auto_minor_version_upgrade  = var.auto_minor_version_upgrade
    allow_major_version_upgrade = var.allow_major_version_upgrade

    enabled_cloudwatch_logs_exports       = var.cloudwatch_log_exports
    monitoring_interval                   = var.monitoring_interval
    monitoring_role_arn                   = local.enhanced_monitoring ? aws_iam_role.rds_monitoring[0].arn : null
    performance_insights_enabled          = var.performance_insights_enabled
    performance_insights_retention_period = var.performance_insights_enabled ? var.performance_insights_retention_period : null

    # Rotation of a supplied credential is independent of configuration changes.
    lifecycle {
        ignore_changes = [password]
    }
}
