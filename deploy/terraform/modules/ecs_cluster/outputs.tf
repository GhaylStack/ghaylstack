output "id" {
    description = "ECS cluster identifier."
    value       = aws_ecs_cluster.this.id
}

output "arn" {
    description = "ECS cluster ARN for service registration."
    value       = aws_ecs_cluster.this.arn
}

output "name" {
    description = "Cluster name used by ECS metrics."
    value       = aws_ecs_cluster.this.name
}
