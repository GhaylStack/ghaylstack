output "primary_endpoint_address" {
    description = "Cache primary endpoint host."
    value       = aws_elasticache_replication_group.this.primary_endpoint_address
}

output "reader_endpoint_address" {
    description = "Cache reader endpoint host."
    value       = aws_elasticache_replication_group.this.reader_endpoint_address
}

output "port" {
    description = "Connection port for cache nodes."
    value       = aws_elasticache_replication_group.this.port
}

output "replication_group_id" {
    description = "Replication group identifier."
    value       = aws_elasticache_replication_group.this.id
}

output "arn" {
    description = "Replication group ARN."
    value       = aws_elasticache_replication_group.this.arn
}

output "security_group_id" {
    description = "Security group attached to the cache."
    value       = aws_security_group.this.id
}

output "subnet_group_name" {
    description = "Subnet group used for cache placement."
    value       = aws_elasticache_subnet_group.this.name
}

output "connection_string" {
    description = "Token-free connection settings. SSL is requested even when transit encryption is disabled."
    value       = format(
        "%s:%d,ssl=True,abortConnect=False",
        aws_elasticache_replication_group.this.primary_endpoint_address,
        aws_elasticache_replication_group.this.port
    )
}
