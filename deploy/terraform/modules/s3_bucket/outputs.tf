output "bucket_name" {
    description = "Application object bucket name."
    value       = aws_s3_bucket.this.id
}

output "bucket_arn" {
    description = "Application object bucket ARN."
    value       = aws_s3_bucket.this.arn
}

output "bucket_domain_name" {
    description = "Bucket DNS name."
    value       = aws_s3_bucket.this.bucket_domain_name
}

output "bucket_regional_domain_name" {
    description = "Regional bucket DNS name used by the origin."
    value       = aws_s3_bucket.this.bucket_regional_domain_name
}

output "cloudfront_domain_name" {
    description = "Distribution hostname, empty when disabled."
    value       = var.enable_cloudfront ? aws_cloudfront_distribution.this[0].domain_name : ""
}

output "cloudfront_distribution_id" {
    description = "Distribution identifier, empty when disabled."
    value       = var.enable_cloudfront ? aws_cloudfront_distribution.this[0].id : ""
}

output "cloudfront_distribution_arn" {
    description = "Distribution ARN, empty when disabled."
    value       = var.enable_cloudfront ? aws_cloudfront_distribution.this[0].arn : ""
}
