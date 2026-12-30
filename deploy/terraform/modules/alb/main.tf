resource "aws_lb" "this" {
    name               = var.name
    load_balancer_type = "application"
    internal           = var.internal
    subnets            = var.subnet_ids
    security_groups    = [var.security_group_id]
    tags               = merge(var.tags, { Name = var.name })

    enable_deletion_protection = var.enable_deletion_protection
    enable_http2               = var.enable_http2
    idle_timeout               = var.idle_timeout
    drop_invalid_header_fields = var.drop_invalid_header_fields
    desync_mitigation_mode     = var.desync_mitigation_mode
    preserve_host_header       = var.preserve_host_header
    xff_header_processing_mode = var.xff_header_processing_mode

    # Each nullable bucket expands to zero or one destination independently.
    dynamic "access_logs" {
        for_each = var.access_logs_bucket[*]
        content {
            enabled = true
            bucket  = access_logs.value
            prefix  = var.access_logs_prefix
        }
    }

    dynamic "connection_logs" {
        for_each = var.connection_logs_bucket[*]
        content {
            enabled = true
            bucket  = connection_logs.value
            prefix  = var.connection_logs_prefix
        }
    }
}

# Workload modules attach their own routes. Unmatched requests receive a
# fixed response on the active application listener.
resource "aws_lb_listener" "http" {
    load_balancer_arn = aws_lb.this.arn
    protocol          = "HTTP"
    port              = 80
    tags              = var.tags

    default_action {
        type = var.enable_https ? "redirect" : "fixed-response"

        dynamic "redirect" {
            for_each = var.enable_https ? [1] : []
            content {
                protocol    = "HTTPS"
                port        = "443"
                status_code = "HTTP_301"
            }
        }

        dynamic "fixed_response" {
            for_each = var.enable_https ? [] : [1]
            content {
                status_code  = "404"
                content_type = "text/plain"
                message_body = "Not configured"
            }
        }
    }
}

resource "aws_lb_listener" "https" {
    count = var.enable_https ? 1 : 0

    load_balancer_arn = aws_lb.this.arn
    protocol          = "HTTPS"
    port              = 443
    certificate_arn   = var.certificate_arn
    ssl_policy        = var.ssl_policy
    tags              = var.tags

    default_action {
        type = "fixed-response"

        fixed_response {
            status_code  = "404"
            content_type = "text/plain"
            message_body = "Not configured"
        }
    }
}

resource "aws_lb_listener_certificate" "additional" {
    for_each = var.enable_https ? toset(var.additional_certificate_arns) : toset([])

    listener_arn    = aws_lb_listener.https[0].arn
    certificate_arn = each.value
}
