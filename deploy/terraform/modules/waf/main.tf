locals {
    metric_prefix = replace(var.name, "-", "")

    # Priorities remain stable when optional groups are disabled.
    managed_groups = [
        {
            name     = "AWSManagedRulesCommonRuleSet"
            priority = 10
            metric   = "CommonRuleSet"
            enabled  = true
        },
        {
            name     = "AWSManagedRulesKnownBadInputsRuleSet"
            priority = 20
            metric   = "KnownBadInputs"
            enabled  = true
        },
        {
            name     = "AWSManagedRulesSQLiRuleSet"
            priority = 30
            metric   = "SQLiRuleSet"
            enabled  = var.enable_sqli_rule_set
        },
        {
            name     = "AWSManagedRulesAmazonIpReputationList"
            priority = 40
            metric   = "IpReputation"
            enabled  = var.enable_ip_reputation_rule_set
        },
        {
            name     = "AWSManagedRulesAnonymousIpList"
            priority = 50
            metric   = "AnonymousIp"
            enabled  = var.enable_anonymous_ip_rule_set
        },
        {
            name     = "AWSManagedRulesLinuxRuleSet"
            priority = 60
            metric   = "LinuxRuleSet"
            enabled  = var.enable_linux_rule_set
        }
    ]
}

resource "aws_wafv2_web_acl" "this" {
    name        = var.name
    description = var.description != "" ? var.description : "WAF for ${var.name}"
    scope       = "REGIONAL"
    tags        = var.tags

    default_action {
        allow {}
    }

    visibility_config {
        cloudwatch_metrics_enabled = true
        sampled_requests_enabled   = true
        metric_name                = "${local.metric_prefix}WebAcl"
    }

    rule {
        name     = "RateLimit"
        priority = 1

        statement {
            rate_based_statement {
                aggregate_key_type = "IP"
                limit              = var.rate_limit
            }
        }

        action {
            block {}
        }

        visibility_config {
            cloudwatch_metrics_enabled = true
            sampled_requests_enabled   = true
            metric_name                = "${local.metric_prefix}RateLimit"
        }
    }

    dynamic "rule" {
        for_each = [for group in local.managed_groups : group if group.enabled]
        iterator = managed

        content {
            name     = managed.value.name
            priority = managed.value.priority

            override_action {
                none {}
            }

            statement {
                managed_rule_group_statement {
                    vendor_name = "AWS"
                    name        = managed.value.name

                    # Individual count overrides apply only to the common group.
                    dynamic "rule_action_override" {
                        for_each = managed.value.name == "AWSManagedRulesCommonRuleSet" ? var.common_ruleset_excluded_rules : []
                        content {
                            name = rule_action_override.value

                            action_to_use {
                                count {}
                            }
                        }
                    }
                }
            }

            visibility_config {
                cloudwatch_metrics_enabled = true
                sampled_requests_enabled   = true
                metric_name                = "${local.metric_prefix}${managed.value.metric}"
            }
        }
    }
}

resource "aws_wafv2_web_acl_association" "this" {
    count = var.associate_alb ? 1 : 0

    resource_arn = var.alb_arn
    web_acl_arn  = aws_wafv2_web_acl.this.arn
}

resource "aws_cloudwatch_log_group" "waf" {
    count = var.enable_logging ? 1 : 0

    name              = "aws-waf-logs-${var.name}"
    retention_in_days = var.log_retention_in_days
    kms_key_id        = var.kms_key_id
    tags              = var.tags
}

resource "aws_wafv2_web_acl_logging_configuration" "this" {
    count = var.enable_logging ? 1 : 0

    resource_arn            = aws_wafv2_web_acl.this.arn
    log_destination_configs = [aws_cloudwatch_log_group.waf[count.index].arn]

    dynamic "redacted_fields" {
        for_each = var.redacted_fields
        iterator = field
        content {
            dynamic "single_header" {
                for_each = field.value.type == "single_header" ? [field.value.name] : []
                content {
                    name = single_header.value
                }
            }
        }
    }
}
