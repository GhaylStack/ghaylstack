output "service_id" {
    description = "Identifier returned by ECS for the service."
    value       = aws_ecs_service.this.id
}

output "service_name" {
    description = "Name of the service within its cluster."
    value       = aws_ecs_service.this.name
}

output "task_definition_arn" {
    description = "Task definition ARN including the registered revision."
    value       = aws_ecs_task_definition.this.arn
}

output "task_definition_family" {
    description = "Task family without a revision number."
    value       = aws_ecs_task_definition.this.family
}

output "security_group_id" {
    description = "Security group for task network interfaces."
    value       = aws_security_group.ecs_service.id
}

output "target_group_arn" {
    description = "ARN of the HTTP target group receiving service traffic."
    value       = aws_lb_target_group.this.arn
}

output "cloudwatch_log_group_name" {
    description = "Log group used by the service container."
    value       = aws_cloudwatch_log_group.this.name
}

output "cloudwatch_log_group_arn" {
    description = "ARN of the service log group."
    value       = aws_cloudwatch_log_group.this.arn
}

output "target_group_arn_suffix" {
    description = "Target group portion of the ALB metric dimensions."
    value       = aws_lb_target_group.this.arn_suffix
}

output "execution_role_arn" {
    description = "Role used by ECS when it prepares a task for launch."
    value       = aws_iam_role.task_execution.arn
}
