output "endpoint" {
    description = "Database host without the port."
    value       = aws_db_instance.this.address
}

output "port" {
    description = "Port on which the instance accepts connections."
    value       = aws_db_instance.this.port
}

output "identifier" {
    description = "Database instance identifier."
    value       = aws_db_instance.this.identifier
}

output "arn" {
    description = "Database instance ARN."
    value       = aws_db_instance.this.arn
}

output "db_name" {
    description = "Initial database on the instance."
    value       = aws_db_instance.this.db_name
}

output "security_group_id" {
    description = "Security group attached to the instance."
    value       = aws_security_group.this.id
}

output "db_subnet_group_name" {
    description = "Subnet group used for database placement."
    value       = aws_db_subnet_group.this.name
}

output "secret_arn" {
    description = "RDS-managed secret ARN, or null for a supplied password."
    value       = var.manage_master_user_password ? aws_db_instance.this.master_user_secret[0].secret_arn : null
}

output "connection_string" {
    description = "PostgreSQL connection settings. Supply authentication separately."
    value       = join(";", [
        "Host=${aws_db_instance.this.address}",
        "Port=${aws_db_instance.this.port}",
        "Database=${aws_db_instance.this.db_name}",
        "Username=${var.username}"
    ])
    sensitive   = true
}
