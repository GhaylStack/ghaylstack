output "web_acl_arn" {
    description = "ARN of the regional web ACL."
    value       = aws_wafv2_web_acl.this.arn
}

output "web_acl_id" {
    description = "ID of the regional web ACL."
    value       = aws_wafv2_web_acl.this.id
}

output "web_acl_capacity" {
    description = "Capacity units consumed by the configured ACL."
    value       = aws_wafv2_web_acl.this.capacity
}

output "log_group_arn" {
    description = "CloudWatch destination ARN, or null when logging is disabled."
    value       = one(aws_cloudwatch_log_group.waf[*].arn)
}
