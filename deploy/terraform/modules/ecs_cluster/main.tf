resource "aws_cloudwatch_log_group" "execute_command" {
    count = var.enable_execute_command_logging ? 1 : 0

    name              = "/aws/ecs/${var.name}/execute-command"
    retention_in_days = var.log_retention_in_days
    kms_key_id        = var.kms_key_id
    tags              = var.tags
}

resource "aws_ecs_cluster" "this" {
    name = var.name
    tags = var.tags

    setting {
        name  = "containerInsights"
        value = var.container_insights ? "enabled" : "disabled"
    }

    # Only configure a destination when this cluster owns a session log group.
    configuration {
        execute_command_configuration {
            logging = var.enable_execute_command_logging ? "OVERRIDE" : "DEFAULT"

            dynamic "log_configuration" {
                for_each = aws_cloudwatch_log_group.execute_command
                iterator = destination

                content {
                    cloud_watch_log_group_name = destination.value.name
                }
            }
        }
    }
}

resource "aws_ecs_cluster_capacity_providers" "this" {
    cluster_name       = aws_ecs_cluster.this.name
    capacity_providers = var.capacity_providers

    dynamic "default_capacity_provider_strategy" {
        for_each = var.default_capacity_provider_strategy
        iterator = allocation

        content {
            capacity_provider = allocation.value.capacity_provider
            weight            = allocation.value.weight
            base              = allocation.value.base
        }
    }
}
