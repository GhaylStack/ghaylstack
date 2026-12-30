# Network and public entry points

output "vpc_id" {
    description = "Application VPC identifier."
    value       = module.network.vpc_id
}

output "vpc_cidr_block" {
    description = "IPv4 range assigned to the application VPC."
    value       = module.network.vpc_cidr_block
}

output "public_subnet_ids" {
    description = "Subnet identifiers for the external load balancer."
    value       = module.network.public_subnet_ids
}

output "private_subnet_ids" {
    description = "Private subnet identifiers for application workloads."
    value       = module.network.private_subnet_ids
}

output "alb_arn" {
    description = "Application load balancer ARN."
    value       = module.alb.arn
}

output "alb_dns_name" {
    description = "Regional DNS name of the load balancer."
    value       = module.alb.dns_name
}

output "alb_zone_id" {
    description = "Hosted zone ID for an alias to the load balancer."
    value       = module.alb.zone_id
}

output "api_url" {
    description = "Selected API origin including the API route prefix."
    value       = "${local.api_origin}/api"
}

output "api_cloudfront_domain" {
    description = "API distribution hostname, or null when the distribution is disabled."
    value       = one(aws_cloudfront_distribution.api[*].domain_name)
}

output "waf_web_acl_arn" {
    description = "ARN of the regional web ACL, or null when disabled."
    value       = one(module.waf[*].web_acl_arn)
}

# Workloads

output "ecs_cluster_id" {
    description = "ECS cluster identifier."
    value       = module.ecs_cluster.id
}

output "ecs_cluster_arn" {
    description = "ECS cluster ARN for task launches."
    value       = module.ecs_cluster.arn
}

output "api_service_name" {
    description = "ECS service running the API."
    value       = module.api_service.service_name
}

output "migrator" {
    description = "Task launch and log settings for the optional database migrator."
    value = one([for task in module.migrator : {
        cluster_arn            = module.ecs_cluster.arn
        task_definition_family = task.task_definition_family
        container_name         = task.container_name
        security_group_id      = task.security_group_id
        subnet_ids             = module.network.private_subnet_ids
        log_group_name         = task.log_group_name
    }])
}

output "alarm_sns_topic_arn" {
    description = "SNS topic receiving alarm notifications, or null when alarms are disabled."
    value       = one(module.alarms[*].sns_topic_arn)
}

# Database, cache and authentication

output "rds_endpoint" {
    description = "PostgreSQL server address."
    value       = module.rds.endpoint
}

output "rds_port" {
    description = "PostgreSQL server port."
    value       = module.rds.port
}

output "rds_secret_arn" {
    description = "Reference to the master secret managed by RDS when enabled."
    value       = module.rds.secret_arn
}

output "redis_endpoint" {
    description = "Primary endpoint of the cache replication group."
    value       = module.redis.primary_endpoint_address
}

output "redis_connection_string" {
    description = "Application connection settings for the cache."
    value       = module.redis.connection_string
    sensitive   = true
}

output "jwt_signing_key_secret_arn" {
    description = "Secrets Manager reference for token signing."
    value       = aws_secretsmanager_secret.jwt_signing_key.arn
}

output "hangfire_password" {
    description = "Generated password for the Hangfire dashboard."
    value       = random_password.hangfire.result
    sensitive   = true
}

# Application assets and frontend publication targets

output "s3_bucket_name" {
    description = "Bucket for application objects."
    value       = module.app_s3.bucket_name
}

output "s3_bucket_arn" {
    description = "ARN of the application object bucket."
    value       = module.app_s3.bucket_arn
}

output "s3_cloudfront_domain" {
    description = "Distribution hostname for application objects."
    value       = module.app_s3.cloudfront_domain_name
}

output "s3_cloudfront_distribution_id" {
    description = "Distribution identifier for application objects."
    value       = module.app_s3.cloudfront_distribution_id
}

output "dashboard_site" {
    description = "Tenant dashboard publication target, or null for an externally hosted dashboard."
    value = one([for site in module.dashboard_site : {
        bucket_name                = site.bucket_name
        cloudfront_distribution_id = site.cloudfront_distribution_id
        cloudfront_domain_name     = site.cloudfront_domain_name
        cloudfront_hosted_zone_id  = site.cloudfront_hosted_zone_id
        url                        = site.url
    }])
}

output "admin_site" {
    description = "Operator publication target, or null for an externally hosted site."
    value = one([for site in module.admin_site : {
        bucket_name                = site.bucket_name
        cloudfront_distribution_id = site.cloudfront_distribution_id
        cloudfront_domain_name     = site.cloudfront_domain_name
        cloudfront_hosted_zone_id  = site.cloudfront_hosted_zone_id
        url                        = site.url
    }])
}
