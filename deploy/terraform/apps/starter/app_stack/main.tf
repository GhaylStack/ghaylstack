locals {
    prefix       = "${var.environment}-${var.region}"
    common_tags  = {}
    development  = var.environment == "dev"
    dotnet_stage = local.development ? "Development" : "Production"
}

module "network" {
    source = "../../../modules/network"

    name            = local.prefix
    cidr_block      = var.vpc_cidr_block
    public_subnets  = var.public_subnets
    private_subnets = var.private_subnets

    enable_nat_gateway             = var.enable_nat_gateway
    single_nat_gateway             = var.single_nat_gateway
    enable_s3_endpoint             = var.enable_s3_endpoint
    enable_ecr_endpoints           = var.enable_ecr_endpoints
    enable_logs_endpoint           = var.enable_logs_endpoint
    enable_secretsmanager_endpoint = var.enable_secretsmanager_endpoint
    enable_flow_logs               = var.enable_flow_logs
    flow_logs_retention_days       = var.flow_logs_retention_days
    tags                           = local.common_tags
}

# Public ingress terminates at the load balancer. API tasks use private subnets.

resource "aws_security_group" "alb" {
    vpc_id      = module.network.vpc_id
    name        = "${local.prefix}-alb"
    description = "ALB security group"
    tags        = merge(local.common_tags, { Name = "${local.prefix}-alb" })
}

resource "aws_vpc_security_group_ingress_rule" "alb_http" {
    security_group_id = aws_security_group.alb.id
    description       = "HTTP from anywhere"
    ip_protocol       = "tcp"
    from_port         = 80
    to_port           = 80
    cidr_ipv4         = "0.0.0.0/0"
}

resource "aws_vpc_security_group_ingress_rule" "alb_https" {
    count = var.enable_https ? 1 : 0

    security_group_id = aws_security_group.alb.id
    description       = "HTTPS from anywhere"
    ip_protocol       = "tcp"
    from_port         = 443
    to_port           = 443
    cidr_ipv4         = "0.0.0.0/0"
}

resource "aws_vpc_security_group_egress_rule" "alb_all" {
    security_group_id = aws_security_group.alb.id
    description       = "All outbound traffic"
    ip_protocol       = "-1"
    cidr_ipv4         = "0.0.0.0/0"
}

module "alb" {
    source = "../../../modules/alb"

    name                       = "${local.prefix}-alb"
    subnet_ids                 = module.network.public_subnet_ids
    security_group_id          = aws_security_group.alb.id
    enable_https               = var.enable_https
    certificate_arn            = var.acm_certificate_arn
    ssl_policy                 = var.ssl_policy
    enable_deletion_protection = var.alb_enable_deletion_protection
    idle_timeout               = var.alb_idle_timeout
    access_logs_bucket         = var.alb_access_logs_bucket
    access_logs_prefix         = var.alb_access_logs_prefix
    tags                       = local.common_tags
}

module "waf" {
    source = "../../../modules/waf"
    count  = var.enable_waf ? 1 : 0

    name                          = "${local.prefix}-waf"
    alb_arn                       = module.alb.arn
    rate_limit                    = var.waf_rate_limit
    enable_sqli_rule_set          = var.waf_enable_sqli_rule_set
    enable_ip_reputation_rule_set = var.waf_enable_ip_reputation_rule_set
    enable_anonymous_ip_rule_set  = var.waf_enable_anonymous_ip_rule_set
    enable_linux_rule_set         = var.waf_enable_linux_rule_set
    enable_logging                = var.waf_enable_logging
    tags                          = local.common_tags
}

data "aws_cloudfront_cache_policy" "caching_disabled" {
    count = var.enable_api_cloudfront ? 1 : 0
    name  = "Managed-CachingDisabled"
}

data "aws_cloudfront_origin_request_policy" "all_viewer_except_host" {
    count = var.enable_api_cloudfront ? 1 : 0
    name  = "Managed-AllViewerExceptHostHeader"
}

resource "aws_cloudfront_distribution" "api" {
    count = var.enable_api_cloudfront ? 1 : 0

    enabled     = true
    comment     = "${local.prefix} API (ALB origin)"
    price_class = var.frontend_cloudfront_price_class
    tags        = local.common_tags

    origin {
        origin_id   = "alb"
        domain_name = module.alb.dns_name

        custom_origin_config {
            origin_protocol_policy = "http-only"
            http_port              = 80
            https_port             = 443
            origin_ssl_protocols   = ["TLSv1.2"]
        }
    }

    default_cache_behavior {
        target_origin_id         = "alb"
        viewer_protocol_policy   = "redirect-to-https"
        allowed_methods          = ["GET", "HEAD", "OPTIONS", "PUT", "POST", "PATCH", "DELETE"]
        cached_methods           = ["GET", "HEAD"]
        cache_policy_id          = data.aws_cloudfront_cache_policy.caching_disabled[0].id
        origin_request_policy_id = data.aws_cloudfront_origin_request_policy.all_viewer_except_host[0].id
    }

    restrictions {
        geo_restriction {
            restriction_type = "none"
        }
    }

    viewer_certificate {
        cloudfront_default_certificate = true
    }
}

# Only these public values are written to the frontend runtime configuration.

locals {
    custom_https = var.enable_https && var.domain_name != null
    api_origin = (
        local.custom_https ? "https://${var.domain_name}" :
        var.enable_api_cloudfront ? "https://${aws_cloudfront_distribution.api[0].domain_name}" :
        "http://${module.alb.dns_name}"
    )

    client_settings = {
        apiBase         = local.api_origin
        defaultTenant   = var.frontend_default_tenant
        defaultLanguage = var.frontend_default_language
    }

    dashboard_origin = (
        var.enable_dashboard_site ? module.dashboard_site[0].url :
        (var.dashboard_url != null) ? var.dashboard_url : ""
    )
    admin_origin = (
        var.enable_admin_site ? module.admin_site[0].url :
        (var.admin_url != null) ? var.admin_url : ""
    )
}

module "dashboard_site" {
    source = "../../../modules/static_site"
    count  = var.enable_dashboard_site ? 1 : 0

    name                       = var.dashboard_s3_bucket_name
    comment                    = "${local.prefix} dashboard (tenant) SPA"
    force_destroy              = local.development
    price_class                = var.frontend_cloudfront_price_class
    aliases                    = var.dashboard_cloudfront_aliases
    acm_certificate_arn        = var.dashboard_cloudfront_certificate_arn
    response_headers_policy_id = var.frontend_response_headers_policy_id
    runtime_config             = merge(local.client_settings, { demoMode = var.dashboard_demo_mode })
    tags                       = local.common_tags
}

module "admin_site" {
    source = "../../../modules/static_site"
    count  = var.enable_admin_site ? 1 : 0

    name                       = var.admin_s3_bucket_name
    comment                    = "${local.prefix} admin (operator) SPA"
    force_destroy              = local.development
    price_class                = var.frontend_cloudfront_price_class
    aliases                    = var.admin_cloudfront_aliases
    acm_certificate_arn        = var.admin_cloudfront_certificate_arn
    response_headers_policy_id = var.frontend_response_headers_policy_id
    runtime_config             = merge(local.client_settings, { dashboardUrl = local.dashboard_origin })
    tags                       = local.common_tags
}

locals {
    # Frontend redirects have a narrower audience than browser requests.
    site_origins = compact([local.admin_origin, local.dashboard_origin])
    cors_origins = compact(concat(
        local.site_origins,
        local.custom_https ? [local.api_origin] : [],
        var.api_extra_cors_origins
    ))

    # Decide rule count from inputs before CloudFront allocates hostnames.
    configure_cors = (
        var.enable_dashboard_site || var.enable_admin_site ||
        (var.dashboard_url != null) || (var.admin_url != null) ||
        local.custom_https || length(var.api_extra_cors_origins) > 0
    )
}

module "app_s3" {
    source = "../../../modules/s3_bucket"

    name                           = var.app_s3_bucket_name
    force_destroy                  = local.development
    versioning_enabled             = var.app_s3_versioning_enabled
    enable_public_read             = var.app_s3_enable_public_read
    public_read_prefix             = var.app_s3_public_read_prefix
    enable_cloudfront              = var.app_s3_enable_cloudfront
    cloudfront_price_class         = var.app_s3_cloudfront_price_class
    cloudfront_aliases             = var.app_s3_cloudfront_aliases
    cloudfront_acm_certificate_arn = var.app_s3_cloudfront_certificate_arn
    enable_intelligent_tiering     = var.app_s3_enable_intelligent_tiering
    lifecycle_rules                = var.app_s3_lifecycle_rules
    tags                           = local.common_tags

    cors_rules = local.configure_cors ? [{
        allowed_origins = local.cors_origins
        allowed_methods = ["GET", "PUT", "POST"]
        allowed_headers = ["*"]
        expose_headers  = ["ETag"]
        max_age_seconds = 3600
    }] : []
}

# Data services accept clients from the VPC range. Their resource lifetimes
# follow the deployment stage independently of workload task counts.

module "rds" {
    source = "../../../modules/rds_postgres"

    name                = "${local.prefix}-postgres"
    vpc_id              = module.network.vpc_id
    vpc_cidr_block      = var.vpc_cidr_block
    subnet_ids          = module.network.private_subnet_ids
    allowed_cidr_blocks = [var.vpc_cidr_block]

    db_name                     = var.db_name
    username                    = var.db_username
    manage_master_user_password = var.db_manage_master_user_password
    password                    = var.db_manage_master_user_password ? null : var.db_password

    engine_version               = var.db_engine_version
    instance_class               = var.db_instance_class
    storage_type                 = var.db_storage_type
    allocated_storage            = var.db_allocated_storage
    max_allocated_storage        = var.db_max_allocated_storage
    multi_az                     = var.db_multi_az
    backup_retention_period      = var.db_backup_retention_period
    deletion_protection          = var.db_deletion_protection
    skip_final_snapshot          = local.development
    final_snapshot_identifier    = local.development ? null : "${local.prefix}-postgres-final"
    create_parameter_group       = var.db_create_parameter_group
    parameters                   = var.db_parameters
    performance_insights_enabled = var.db_enable_performance_insights
    monitoring_interval          = var.db_enable_enhanced_monitoring ? var.db_monitoring_interval : 0
    tags                         = local.common_tags
}

module "redis" {
    source = "../../../modules/elasticache_redis"

    name                       = "${local.prefix}-redis"
    vpc_id                     = module.network.vpc_id
    vpc_cidr_block             = var.vpc_cidr_block
    subnet_ids                 = module.network.private_subnet_ids
    allowed_cidr_blocks        = [var.vpc_cidr_block]
    engine                     = var.redis_engine
    engine_version             = var.redis_engine_version
    node_type                  = var.redis_node_type
    num_cache_clusters         = var.redis_num_cache_clusters
    automatic_failover_enabled = var.redis_automatic_failover_enabled
    transit_encryption_enabled = var.redis_transit_encryption_enabled
    skip_final_snapshot        = local.development
    tags                       = local.common_tags
}

# The managed RDS secret contains JSON. The application consumes a separate
# secret version holding a complete connection string.

data "aws_secretsmanager_secret_version" "rds_password" {
    count     = var.db_manage_master_user_password ? 1 : 0
    secret_id = module.rds.secret_arn
}

locals {
    database_password = (
        var.db_manage_master_user_password ?
        jsondecode(data.aws_secretsmanager_secret_version.rds_password[0].secret_string).password :
        var.db_password
    )

    database_connection = join("", [
        "Host=${module.rds.endpoint};",
        "Port=${module.rds.port};",
        "Database=${var.db_name};",
        "Username=${var.db_username};",
        "Password=${local.database_password};",
        "Pooling=true;",
        "SSL Mode=Require;",
        "Trust Server Certificate=true;"
    ])
}

resource "aws_secretsmanager_secret" "db_connection_string" {
    count = var.db_manage_master_user_password ? 1 : 0

    name        = "${var.environment}-db-connection-string"
    description = "Full PostgreSQL connection string for .NET application"
    tags        = local.common_tags
}

resource "aws_secretsmanager_secret_version" "db_connection_string" {
    count = var.db_manage_master_user_password ? 1 : 0

    secret_id     = aws_secretsmanager_secret.db_connection_string[0].id
    secret_string = local.database_connection
}

resource "random_password" "jwt_signing_key" {
    length  = 64
    special = false
}

resource "aws_secretsmanager_secret" "jwt_signing_key" {
    name        = "${var.environment}-jwt-signing-key"
    description = "HMAC signing key for GhaylStack API JWTs."
    tags        = local.common_tags
}

resource "aws_secretsmanager_secret_version" "jwt_signing_key" {
    secret_id     = aws_secretsmanager_secret.jwt_signing_key.id
    secret_string = random_password.jwt_signing_key.result
}

resource "random_password" "hangfire" {
    length           = 24
    special          = true
    override_special = "!@#%^-_=+"
}

resource "aws_secretsmanager_secret" "hangfire_password" {
    name        = "${var.environment}-hangfire-password"
    description = "Hangfire dashboard password for the GhaylStack API."
    tags        = local.common_tags
}

resource "aws_secretsmanager_secret_version" "hangfire_password" {
    secret_id     = aws_secretsmanager_secret.hangfire_password.id
    secret_string = random_password.hangfire.result
}

# Only the API task role receives application bucket access.

data "aws_iam_policy_document" "api_task_assume" {
    statement {
        effect  = "Allow"
        actions = ["sts:AssumeRole"]

        principals {
            type        = "Service"
            identifiers = ["ecs-tasks.amazonaws.com"]
        }
    }
}

resource "aws_iam_role" "api_task" {
    name               = "${var.environment}-api-task"
    assume_role_policy = data.aws_iam_policy_document.api_task_assume.json
    tags               = local.common_tags
}

data "aws_iam_policy_document" "api_task_s3" {
    statement {
        sid       = "AllowBucketReadWrite"
        effect    = "Allow"
        actions   = ["s3:PutObject", "s3:DeleteObject", "s3:GetObject", "s3:ListBucket"]
        resources = [module.app_s3.bucket_arn, "${module.app_s3.bucket_arn}/*"]
    }
}

resource "aws_iam_role_policy" "api_task_s3" {
    name   = "${var.environment}-api-task-s3"
    role   = aws_iam_role.api_task.id
    policy = data.aws_iam_policy_document.api_task_s3.json
}

# Workload configuration. The migration task shares references to application
# secrets but receives its own environment and no object storage permissions.

locals {
    workload_secrets = concat(
        [
            {
                name      = "JwtOptions__SigningKey"
                valueFrom = aws_secretsmanager_secret.jwt_signing_key.arn
            },
            {
                name      = "HangfireOptions__Password"
                valueFrom = aws_secretsmanager_secret.hangfire_password.arn
            }
        ],
        var.db_manage_master_user_password ? [{
            name      = "DatabaseOptions__ConnectionString"
            valueFrom = aws_secretsmanager_secret.db_connection_string[0].arn
        }] : []
    )

    database_environment = var.db_manage_master_user_password ? {} : {
        DatabaseOptions__ConnectionString = local.database_connection
    }
    cache_namespace = (var.redis_key_prefix == "") ? {} : {
        CachingOptions__KeyPrefix = var.redis_key_prefix
    }

    cors_environment = {
        for index, origin in local.cors_origins :
        "CorsOptions__AllowedOrigins__${index}" => origin
    }
    frontend_environment = merge(
        {
            for index, origin in local.site_origins :
            "FrontendOptions__AllowedOrigins__${index}" => origin
        },
        {
            FrontendOptions__DefaultOrigin = (local.dashboard_origin != "") ? local.dashboard_origin : local.admin_origin
        }
    )

    object_host = module.app_s3.cloudfront_domain_name
    api_environment = merge(
        {
            ASPNETCORE_ENVIRONMENT     = local.dotnet_stage
            CachingOptions__Redis      = module.redis.connection_string
            Storage__Provider          = "s3"
            Storage__S3__Bucket        = var.app_s3_bucket_name
            Storage__S3__PublicBaseUrl = (local.object_host == "") ? "" : "https://${local.object_host}"
            OriginOptions__OriginUrl   = local.api_origin
            HangfireOptions__Username  = var.hangfire_username
        },
        local.database_environment,
        local.cors_environment,
        local.frontend_environment,
        local.cache_namespace,
        var.api_extra_environment_variables
    )

    migrator_environment = merge(
        {
            DOTNET_ENVIRONMENT                  = local.dotnet_stage
            DatabaseOptions__Provider           = "POSTGRESQL"
            DatabaseOptions__MigrationsAssembly = "GhaylStack.Migrations.PostgreSQL"
            HangfireOptions__Username           = var.hangfire_username
        },
        local.database_environment,
        (var.seed_default_admin_password == null) ? {} : {
            Seed__DefaultAdminPassword = var.seed_default_admin_password
        },
        (var.seed_demo_password == null) ? {} : {
            Seed__DemoPassword = var.seed_demo_password
        },
        local.cache_namespace,
        var.migrator_extra_environment_variables
    )
}

module "ecs_cluster" {
    source = "../../../modules/ecs_cluster"

    name               = "${local.prefix}-cluster"
    container_insights = var.enable_container_insights
    tags               = local.common_tags
}

module "api_service" {
    source = "../../../modules/ecs_service"

    name                  = "${var.environment}-api"
    region                = var.region
    cluster_arn           = module.ecs_cluster.arn
    task_role_arn         = aws_iam_role.api_task.arn
    container_image       = "${var.container_registry}/${var.api_image_name}:${var.container_image_tag}"
    container_port        = var.api_container_port
    cpu                   = var.api_cpu
    memory                = var.api_memory
    desired_count         = var.api_desired_count
    environment_variables = local.api_environment
    secrets               = local.workload_secrets
    tags                  = local.common_tags

    vpc_id                 = module.network.vpc_id
    vpc_cidr_block         = module.network.vpc_cidr_block
    subnet_ids             = module.network.private_subnet_ids
    assign_public_ip       = false
    listener_arn           = var.enable_https ? module.alb.https_listener_arn : module.alb.http_listener_arn
    listener_rule_priority = 10
    path_patterns          = ["/api/*", "/scalar*", "/health*", "/swagger*", "/openapi*"]

    health_check_path              = "/health/live"
    health_check_healthy_threshold = var.api_health_check_healthy_threshold
    deregistration_delay           = var.api_deregistration_delay
    container_health_check = {
        command      = ["CMD", "bash", "-c", "exec 3<>/dev/tcp/127.0.0.1/${var.api_container_port}"]
        interval     = 30
        timeout      = 5
        retries      = 3
        start_period = 60
    }

    enable_circuit_breaker   = var.api_enable_circuit_breaker
    use_fargate_spot         = var.api_use_fargate_spot
    enable_autoscaling       = var.api_enable_autoscaling
    autoscaling_min_capacity = var.api_autoscaling_min_capacity
    autoscaling_max_capacity = var.api_autoscaling_max_capacity
    autoscaling_cpu_target   = var.api_autoscaling_cpu_target
}

module "migrator" {
    source = "../../../modules/ecs_task"
    count  = var.enable_migrator ? 1 : 0

    name                  = "${var.environment}-db-migrator"
    region                = var.region
    vpc_id                = module.network.vpc_id
    container_image       = "${var.container_registry}/${var.migrator_image_name}:${var.container_image_tag}"
    command               = var.migrator_command
    cpu                   = var.migrator_cpu
    memory                = var.migrator_memory
    environment_variables = local.migrator_environment
    secrets               = local.workload_secrets
    tags                  = local.common_tags
}

module "alarms" {
    source = "../../../modules/cloudwatch_alarms"
    count  = var.enable_alarms ? 1 : 0

    name                       = local.prefix
    alarm_email_addresses      = var.alarm_email_addresses
    rds_instance_identifier    = module.rds.identifier
    redis_replication_group_id = module.redis.replication_group_id
    alb_arn_suffix             = module.alb.arn_suffix
    tags                       = local.common_tags

    ecs_services = {
        api = {
            cluster_name = module.ecs_cluster.name
            service_name = module.api_service.service_name
        }
    }
    alb_target_group_arns = {
        api = {
            target_group_arn_suffix = module.api_service.target_group_arn_suffix
        }
    }
}
