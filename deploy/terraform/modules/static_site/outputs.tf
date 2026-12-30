output "bucket_name" {
    description = "Site bucket name for content uploads."
    value       = aws_s3_bucket.this.id
}

output "bucket_arn" {
    description = "ARN of the site bucket."
    value       = aws_s3_bucket.this.arn
}

output "bucket_regional_domain_name" {
    description = "Regional S3 hostname serving the origin."
    value       = aws_s3_bucket.this.bucket_regional_domain_name
}

output "cloudfront_distribution_id" {
    description = "CloudFront distribution ID for cache invalidations."
    value       = aws_cloudfront_distribution.this.id
}

output "cloudfront_distribution_arn" {
    description = "ARN of the distribution authorized to read site objects."
    value       = aws_cloudfront_distribution.this.arn
}

output "cloudfront_domain_name" {
    description = "Hostname assigned by CloudFront."
    value       = aws_cloudfront_distribution.this.domain_name
}

output "cloudfront_hosted_zone_id" {
    description = "CloudFront hosted zone ID for DNS aliases."
    value       = aws_cloudfront_distribution.this.hosted_zone_id
}

output "url" {
    description = "HTTPS URL using the first alias or the CloudFront hostname."
    value       = "https://${length(var.aliases) > 0 ? var.aliases[0] : aws_cloudfront_distribution.this.domain_name}"
}
