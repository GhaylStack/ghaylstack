resource "aws_sns_topic" "alarms" {
    name              = "${var.name}-alarms"
    kms_master_key_id = var.kms_key_id
    tags              = var.tags
}

resource "aws_sns_topic_subscription" "email" {
    for_each = toset(var.alarm_email_addresses)

    topic_arn = aws_sns_topic.alarms.arn
    protocol  = "email"
    endpoint  = each.key
}

locals {
    notifications = [aws_sns_topic.alarms.arn]

    # Preserve empty strings as supplied IDs. Only null opts a family out.
    database_count = var.rds_instance_identifier != null ? 1 : 0
    cache_count    = var.redis_replication_group_id != null ? 1 : 0
    balancer_count = var.alb_arn_suffix != null ? 1 : 0

    database_dimensions = { DBInstanceIdentifier = var.rds_instance_identifier }
    cache_dimensions    = { ReplicationGroupId = var.redis_replication_group_id }
    balancer_dimensions = { LoadBalancer = var.alb_arn_suffix }

    # CloudWatch publishes storage in bytes and read latency in seconds.
    free_storage_bytes   = var.rds_free_storage_threshold_gb * 1073741824
    read_latency_seconds = var.rds_read_latency_threshold_ms / 1000
}

# Each service keeps its own state key and its own cluster dimension.
resource "aws_cloudwatch_metric_alarm" "ecs_cpu_high" {
    for_each = var.ecs_services

    alarm_name        = "${each.key}-cpu-high"
    alarm_description = "ECS service ${each.key} CPU utilization above ${var.ecs_cpu_threshold}%"
    namespace         = "AWS/ECS"
    metric_name       = "CPUUtilization"

    dimensions = {
        ClusterName = each.value.cluster_name
        ServiceName = each.value.service_name
    }

    statistic           = "Average"
    period              = 300
    evaluation_periods  = 3
    comparison_operator = "GreaterThanThreshold"
    threshold           = var.ecs_cpu_threshold
    treat_missing_data  = "breaching"

    alarm_actions = local.notifications
    ok_actions    = local.notifications
    tags          = var.tags
}

resource "aws_cloudwatch_metric_alarm" "ecs_memory_high" {
    for_each = var.ecs_services

    alarm_name        = "${each.key}-memory-high"
    alarm_description = "ECS service ${each.key} memory utilization above ${var.ecs_memory_threshold}%"
    namespace         = "AWS/ECS"
    metric_name       = "MemoryUtilization"

    dimensions = {
        ClusterName = each.value.cluster_name
        ServiceName = each.value.service_name
    }

    statistic           = "Average"
    period              = 300
    evaluation_periods  = 3
    comparison_operator = "GreaterThanThreshold"
    threshold           = var.ecs_memory_threshold
    treat_missing_data  = "breaching"

    alarm_actions = local.notifications
    ok_actions    = local.notifications
    tags          = var.tags
}

resource "aws_cloudwatch_metric_alarm" "ecs_running_tasks" {
    for_each = var.ecs_services

    alarm_name        = "${each.key}-no-running-tasks"
    alarm_description = "ECS service ${each.key} has zero running tasks"
    namespace         = "AWS/ECS"
    metric_name       = "RunningTaskCount"

    dimensions = {
        ClusterName = each.value.cluster_name
        ServiceName = each.value.service_name
    }

    statistic           = "Average"
    period              = 60
    evaluation_periods  = 2
    comparison_operator = "LessThanThreshold"
    threshold           = 1
    treat_missing_data  = "breaching"

    alarm_actions = local.notifications
    ok_actions    = local.notifications
    tags          = var.tags
}

# RDS metrics use the instance ID across all four alarms.
resource "aws_cloudwatch_metric_alarm" "rds_cpu_high" {
    count = local.database_count

    alarm_name        = "${var.name}-rds-cpu-high"
    alarm_description = "RDS CPU utilization above ${var.rds_cpu_threshold}%"
    namespace         = "AWS/RDS"
    metric_name       = "CPUUtilization"

    dimensions = local.database_dimensions

    statistic           = "Average"
    period              = 300
    evaluation_periods  = 3
    comparison_operator = "GreaterThanThreshold"
    threshold           = var.rds_cpu_threshold
    treat_missing_data  = "breaching"

    alarm_actions = local.notifications
    ok_actions    = local.notifications
    tags          = var.tags
}

resource "aws_cloudwatch_metric_alarm" "rds_free_storage_low" {
    count = local.database_count

    alarm_name        = "${var.name}-rds-storage-low"
    alarm_description = "RDS free storage below ${var.rds_free_storage_threshold_gb} GB"
    namespace         = "AWS/RDS"
    metric_name       = "FreeStorageSpace"

    dimensions = local.database_dimensions

    statistic           = "Average"
    period              = 300
    evaluation_periods  = 2
    comparison_operator = "LessThanThreshold"
    threshold           = local.free_storage_bytes
    treat_missing_data  = "breaching"

    alarm_actions = local.notifications
    ok_actions    = local.notifications
    tags          = var.tags
}

resource "aws_cloudwatch_metric_alarm" "rds_connections_high" {
    count = local.database_count

    alarm_name        = "${var.name}-rds-connections-high"
    alarm_description = "RDS connections above ${var.rds_connections_threshold}"
    namespace         = "AWS/RDS"
    metric_name       = "DatabaseConnections"

    dimensions = local.database_dimensions

    statistic           = "Average"
    period              = 300
    evaluation_periods  = 3
    comparison_operator = "GreaterThanThreshold"
    threshold           = var.rds_connections_threshold
    treat_missing_data  = "notBreaching"

    alarm_actions = local.notifications
    ok_actions    = local.notifications
    tags          = var.tags
}

resource "aws_cloudwatch_metric_alarm" "rds_read_latency" {
    count = local.database_count

    alarm_name        = "${var.name}-rds-read-latency-high"
    alarm_description = "RDS read latency above ${var.rds_read_latency_threshold_ms} ms"
    namespace         = "AWS/RDS"
    metric_name       = "ReadLatency"

    dimensions = local.database_dimensions

    statistic           = "Average"
    period              = 300
    evaluation_periods  = 3
    comparison_operator = "GreaterThanThreshold"
    threshold           = local.read_latency_seconds
    treat_missing_data  = "notBreaching"

    alarm_actions = local.notifications
    ok_actions    = local.notifications
    tags          = var.tags
}

# Monitor the whole cache replication group.
resource "aws_cloudwatch_metric_alarm" "redis_cpu_high" {
    count = local.cache_count

    alarm_name        = "${var.name}-redis-cpu-high"
    alarm_description = "Redis engine CPU utilization above ${var.redis_cpu_threshold}%"
    namespace         = "AWS/ElastiCache"
    metric_name       = "EngineCPUUtilization"

    dimensions = local.cache_dimensions

    statistic           = "Average"
    period              = 300
    evaluation_periods  = 3
    comparison_operator = "GreaterThanThreshold"
    threshold           = var.redis_cpu_threshold
    treat_missing_data  = "breaching"

    alarm_actions = local.notifications
    ok_actions    = local.notifications
    tags          = var.tags
}

resource "aws_cloudwatch_metric_alarm" "redis_memory_high" {
    count = local.cache_count

    alarm_name        = "${var.name}-redis-memory-high"
    alarm_description = "Redis memory usage above ${var.redis_memory_threshold}%"
    namespace         = "AWS/ElastiCache"
    metric_name       = "DatabaseMemoryUsagePercentage"

    dimensions = local.cache_dimensions

    statistic           = "Average"
    period              = 300
    evaluation_periods  = 3
    comparison_operator = "GreaterThanThreshold"
    threshold           = var.redis_memory_threshold
    treat_missing_data  = "breaching"

    alarm_actions = local.notifications
    ok_actions    = local.notifications
    tags          = var.tags
}

resource "aws_cloudwatch_metric_alarm" "redis_evictions" {
    count = local.cache_count

    alarm_name        = "${var.name}-redis-evictions"
    alarm_description = "Redis evictions detected (above ${var.redis_evictions_threshold})"
    namespace         = "AWS/ElastiCache"
    metric_name       = "Evictions"

    dimensions = local.cache_dimensions

    statistic           = "Sum"
    period              = 300
    evaluation_periods  = 2
    comparison_operator = "GreaterThanThreshold"
    threshold           = var.redis_evictions_threshold
    treat_missing_data  = "notBreaching"

    alarm_actions = local.notifications
    ok_actions    = local.notifications
    tags          = var.tags
}

# Keep responses generated by the load balancer separate from backend errors.
resource "aws_cloudwatch_metric_alarm" "alb_5xx_errors" {
    count = local.balancer_count

    alarm_name        = "${var.name}-alb-5xx-high"
    alarm_description = "ALB 5xx error count above ${var.alb_5xx_threshold}"
    namespace         = "AWS/ApplicationELB"
    metric_name       = "HTTPCode_ELB_5XX_Count"

    dimensions = local.balancer_dimensions

    statistic           = "Sum"
    period              = 300
    evaluation_periods  = 2
    comparison_operator = "GreaterThanThreshold"
    threshold           = var.alb_5xx_threshold
    treat_missing_data  = "notBreaching"

    alarm_actions = local.notifications
    ok_actions    = local.notifications
    tags          = var.tags
}

resource "aws_cloudwatch_metric_alarm" "alb_target_5xx_errors" {
    count = local.balancer_count

    alarm_name        = "${var.name}-alb-target-5xx-high"
    alarm_description = "ALB target 5xx error count above ${var.alb_target_5xx_threshold}"
    namespace         = "AWS/ApplicationELB"
    metric_name       = "HTTPCode_Target_5XX_Count"

    dimensions = local.balancer_dimensions

    statistic           = "Sum"
    period              = 300
    evaluation_periods  = 2
    comparison_operator = "GreaterThanThreshold"
    threshold           = var.alb_target_5xx_threshold
    treat_missing_data  = "notBreaching"

    alarm_actions = local.notifications
    ok_actions    = local.notifications
    tags          = var.tags
}

resource "aws_cloudwatch_metric_alarm" "alb_response_time" {
    count = local.balancer_count

    alarm_name        = "${var.name}-alb-response-time-high"
    alarm_description = "ALB target response time above ${var.alb_response_time_threshold}s"
    namespace         = "AWS/ApplicationELB"
    metric_name       = "TargetResponseTime"

    dimensions = local.balancer_dimensions

    statistic           = "Average"
    period              = 300
    evaluation_periods  = 3
    comparison_operator = "GreaterThanThreshold"
    threshold           = var.alb_response_time_threshold
    treat_missing_data  = "notBreaching"

    alarm_actions = local.notifications
    ok_actions    = local.notifications
    tags          = var.tags
}

# Target map keys control these alarms independently of the three ALB alarms.
resource "aws_cloudwatch_metric_alarm" "alb_unhealthy_hosts" {
    for_each = var.alb_target_group_arns

    alarm_name        = "${each.key}-unhealthy-hosts"
    alarm_description = "Unhealthy targets detected for ${each.key}"
    namespace         = "AWS/ApplicationELB"
    metric_name       = "UnHealthyHostCount"

    dimensions = {
        LoadBalancer = var.alb_arn_suffix
        TargetGroup  = each.value.target_group_arn_suffix
    }

    statistic           = "Maximum"
    period              = 60
    evaluation_periods  = 3
    comparison_operator = "GreaterThanThreshold"
    threshold           = 0
    treat_missing_data  = "notBreaching"

    alarm_actions = local.notifications
    ok_actions    = local.notifications
    tags          = var.tags
}
