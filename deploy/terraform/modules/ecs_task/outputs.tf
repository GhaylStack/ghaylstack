output "task_definition_arn" {
    description = "Task definition ARN including the registered revision."
    value       = aws_ecs_task_definition.this.arn
}

output "task_definition_family" {
    description = "Task family without a revision number."
    value       = aws_ecs_task_definition.this.family
}

output "container_name" {
    description = "Container name for launch overrides."
    value       = var.name
}

output "security_group_id" {
    description = "Security group for task network interfaces."
    value       = aws_security_group.this.id
}

output "log_group_name" {
    description = "Log group used by the migrator container."
    value       = aws_cloudwatch_log_group.this.name
}
