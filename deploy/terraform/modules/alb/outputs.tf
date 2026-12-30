output "arn" {
    description = "Application load balancer ARN."
    value       = aws_lb.this.arn
}

output "id" {
    description = "Application load balancer ID."
    value       = aws_lb.this.id
}

output "dns_name" {
    description = "DNS hostname assigned by the load balancer service."
    value       = aws_lb.this.dns_name
}

output "zone_id" {
    description = "Canonical hosted zone ID for DNS aliases."
    value       = aws_lb.this.zone_id
}

output "http_listener_arn" {
    description = "Port 80 listener ARN, including when HTTP redirects to HTTPS."
    value       = aws_lb_listener.http.arn
}

output "https_listener_arn" {
    description = "Port 443 listener ARN, or null when HTTPS is disabled."
    value       = one(aws_lb_listener.https[*].arn)
}

output "listener_arn" {
    description = "Listener ARN for workload routing rules. HTTPS takes precedence when enabled."
    value       = var.enable_https ? aws_lb_listener.https[0].arn : aws_lb_listener.http.arn
}

output "arn_suffix" {
    description = "Load balancer ARN suffix for metrics."
    value       = aws_lb.this.arn_suffix
}
