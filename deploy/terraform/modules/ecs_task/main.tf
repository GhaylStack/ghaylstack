resource "aws_cloudwatch_log_group" "this" {
    name              = "/ecs/${var.name}"
    retention_in_days = var.log_retention_in_days
    kms_key_id        = var.kms_key_id
    tags              = var.tags
}

resource "aws_security_group" "this" {
    name        = "${var.name}-ecs"
    description = "Security group for one-shot ECS task ${var.name}"
    vpc_id      = var.vpc_id
    tags        = merge(var.tags, { Name = "${var.name}-ecs-sg" })
}

resource "aws_vpc_security_group_egress_rule" "all" {
    security_group_id = aws_security_group.this.id
    description       = "Allow all outbound traffic"
    cidr_ipv4         = "0.0.0.0/0"
    ip_protocol       = "-1"
    tags              = var.tags
}

# The agent uses this identity to prepare the container. Application code
# receives only the optional task role supplied by the caller.
data "aws_iam_policy_document" "task_execution_assume" {
    statement {
        effect  = "Allow"
        actions = ["sts:AssumeRole"]

        principals {
            type        = "Service"
            identifiers = ["ecs-tasks.amazonaws.com"]
        }
    }
}

resource "aws_iam_role" "task_execution" {
    name               = "${var.name}-task-execution"
    assume_role_policy = data.aws_iam_policy_document.task_execution_assume.json
    tags               = var.tags
}

resource "aws_iam_role_policy_attachment" "task_execution" {
    role       = aws_iam_role.task_execution.name
    policy_arn = "arn:aws:iam::aws:policy/service-role/AmazonECSTaskExecutionRolePolicy"
}

resource "aws_iam_role_policy" "task_execution_secrets" {
    count = length(var.secrets) > 0 ? 1 : 0

    role = aws_iam_role.task_execution.name
    name = "${var.name}-secrets-access"

    policy = jsonencode({
        Version = "2012-10-17"
        Statement = [{
            Effect   = "Allow"
            Action   = ["secretsmanager:GetSecretValue"]
            Resource = [for ref in var.secrets : ref.valueFrom]
        }]
    })
}

locals {
    container = {
        name                   = var.name
        image                  = var.container_image
        essential              = true
        readonlyRootFilesystem = var.readonly_root_filesystem
        linuxParameters        = { initProcessEnabled = true }

        # Map iteration produces a stable lexical order. Secret references keep
        # their original list order and are resolved by ECS at launch.
        environment = [
            for key, setting in var.environment_variables : {
                name  = key
                value = setting
            }
        ]
        secrets = var.secrets

        logConfiguration = {
            logDriver = "awslogs"
            options = {
                awslogs-group         = aws_cloudwatch_log_group.this.name
                awslogs-region        = var.region
                awslogs-stream-prefix = var.name
            }
        }

        command = var.command
    }
}

resource "aws_ecs_task_definition" "this" {
    family                   = var.name
    requires_compatibilities = ["FARGATE"]
    network_mode             = "awsvpc"
    cpu                      = var.cpu
    memory                   = var.memory
    execution_role_arn       = aws_iam_role.task_execution.arn
    task_role_arn            = var.task_role_arn
    container_definitions    = jsonencode([local.container])
    tags                     = var.tags

    runtime_platform {
        operating_system_family = "LINUX"
        cpu_architecture        = var.cpu_architecture
    }
}
