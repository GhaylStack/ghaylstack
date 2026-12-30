# The keys in these maps become persistent resource addresses.
locals {
    shared_nat = var.enable_nat_gateway && var.single_nat_gateway

    # Each allocation key maps to the public subnet that will host its NAT.
    public_keys    = keys(var.public_subnets)
    nat_candidates = local.shared_nat ? tomap({ single = local.public_keys[0] }) : zipmap(local.public_keys, local.public_keys)
    nat_placements = var.enable_nat_gateway ? local.nat_candidates : tomap({})

    private_table_keys = local.shared_nat ? toset(["single"]) : toset(keys(var.private_subnets))
}

resource "aws_vpc" "this" {
    cidr_block           = var.cidr_block
    enable_dns_support   = true
    enable_dns_hostnames = true
    tags                 = merge(var.tags, { Name = "${var.name}-vpc" })
}

# Manage the default group with an empty rule set.
resource "aws_default_security_group" "this" {
    vpc_id = aws_vpc.this.id
    tags   = merge(var.tags, { Name = "${var.name}-default-sg-DO-NOT-USE" })
}

resource "aws_internet_gateway" "this" {
    vpc_id = aws_vpc.this.id
    tags   = merge(var.tags, { Name = "${var.name}-igw" })
}

resource "aws_subnet" "public" {
    for_each = var.public_subnets

    vpc_id                  = aws_vpc.this.id
    availability_zone       = each.value.az
    cidr_block              = each.value.cidr_block
    map_public_ip_on_launch = true

    tags = merge(var.tags, {
        Name = "${var.name}-public-${each.key}"
        Type = "public"
    })
}

resource "aws_route_table" "public" {
    vpc_id = aws_vpc.this.id
    tags   = merge(var.tags, { Name = "${var.name}-public" })
}

resource "aws_route" "public_internet_gateway" {
    route_table_id         = aws_route_table.public.id
    destination_cidr_block = "0.0.0.0/0"
    gateway_id             = aws_internet_gateway.this.id
}

resource "aws_route_table_association" "public" {
    for_each = aws_subnet.public

    subnet_id      = each.value.id
    route_table_id = aws_route_table.public.id
}

resource "aws_eip" "nat" {
    for_each   = local.nat_placements
    depends_on = [aws_internet_gateway.this]

    domain = "vpc"
    tags   = merge(var.tags, { Name = "${var.name}-nat-${each.key}" })
}

resource "aws_nat_gateway" "this" {
    for_each   = local.nat_placements
    depends_on = [aws_internet_gateway.this]

    allocation_id = aws_eip.nat[each.key].id
    subnet_id     = aws_subnet.public[each.value].id
    tags          = merge(var.tags, { Name = "${var.name}-nat-${each.key}" })
}

resource "aws_subnet" "private" {
    for_each = var.private_subnets

    vpc_id            = aws_vpc.this.id
    availability_zone = each.value.az
    cidr_block        = each.value.cidr_block

    tags = merge(var.tags, {
        Name = "${var.name}-private-${each.key}"
        Type = "private"
    })
}

resource "aws_route_table" "private" {
    for_each = local.private_table_keys

    vpc_id = aws_vpc.this.id
    tags   = merge(var.tags, { Name = "${var.name}-private-${each.key}" })
}

resource "aws_route_table_association" "private" {
    for_each = aws_subnet.private

    subnet_id      = each.value.id
    route_table_id = aws_route_table.private[local.shared_nat ? "single" : each.key].id
}

resource "aws_route" "private_nat_gateway" {
    for_each = var.enable_nat_gateway ? local.private_table_keys : toset([])

    route_table_id         = aws_route_table.private[each.key].id
    destination_cidr_block = "0.0.0.0/0"
    # Distributed gateways pair with private tables strictly by key.
    nat_gateway_id = aws_nat_gateway.this[each.key].id
}

data "aws_region" "current" {}

locals {
    service_prefix     = "com.amazonaws.${data.aws_region.current.region}"
    private_subnet_ids = values(aws_subnet.private)[*].id
    needs_interface    = var.enable_ecr_endpoints || var.enable_logs_endpoint || var.enable_secretsmanager_endpoint
}

resource "aws_vpc_endpoint" "s3" {
    count = var.enable_s3_endpoint ? 1 : 0

    vpc_id            = aws_vpc.this.id
    service_name      = "${local.service_prefix}.s3"
    vpc_endpoint_type = "Gateway"
    route_table_ids   = concat([aws_route_table.public.id], values(aws_route_table.private)[*].id)
    tags              = merge(var.tags, { Name = "${var.name}-s3-endpoint" })
}

resource "aws_security_group" "vpc_endpoints" {
    count = local.needs_interface ? 1 : 0

    name        = "${var.name}-vpc-endpoints"
    description = "Security group for VPC endpoints"
    vpc_id      = aws_vpc.this.id
    tags        = merge(var.tags, { Name = "${var.name}-vpc-endpoints-sg" })

    ingress {
        description = "HTTPS from VPC"
        protocol    = "tcp"
        from_port   = 443
        to_port     = 443
        cidr_blocks = [aws_vpc.this.cidr_block]
    }

    egress {
        description = "HTTPS to VPC"
        protocol    = "tcp"
        from_port   = 443
        to_port     = 443
        cidr_blocks = [aws_vpc.this.cidr_block]
    }
}

resource "aws_vpc_endpoint" "ecr_api" {
    count = var.enable_ecr_endpoints ? 1 : 0

    vpc_id              = aws_vpc.this.id
    service_name        = "${local.service_prefix}.ecr.api"
    vpc_endpoint_type   = "Interface"
    private_dns_enabled = true
    subnet_ids          = local.private_subnet_ids
    security_group_ids  = aws_security_group.vpc_endpoints[*].id
    tags                = merge(var.tags, { Name = "${var.name}-ecr-api-endpoint" })
}

resource "aws_vpc_endpoint" "ecr_dkr" {
    count = var.enable_ecr_endpoints ? 1 : 0

    vpc_id              = aws_vpc.this.id
    service_name        = "${local.service_prefix}.ecr.dkr"
    vpc_endpoint_type   = "Interface"
    private_dns_enabled = true
    subnet_ids          = local.private_subnet_ids
    security_group_ids  = aws_security_group.vpc_endpoints[*].id
    tags                = merge(var.tags, { Name = "${var.name}-ecr-dkr-endpoint" })
}

resource "aws_vpc_endpoint" "logs" {
    count = var.enable_logs_endpoint ? 1 : 0

    vpc_id              = aws_vpc.this.id
    service_name        = "${local.service_prefix}.logs"
    vpc_endpoint_type   = "Interface"
    private_dns_enabled = true
    subnet_ids          = local.private_subnet_ids
    security_group_ids  = aws_security_group.vpc_endpoints[*].id
    tags                = merge(var.tags, { Name = "${var.name}-logs-endpoint" })
}

resource "aws_vpc_endpoint" "secretsmanager" {
    count = var.enable_secretsmanager_endpoint ? 1 : 0

    vpc_id              = aws_vpc.this.id
    service_name        = "${local.service_prefix}.secretsmanager"
    vpc_endpoint_type   = "Interface"
    private_dns_enabled = true
    subnet_ids          = local.private_subnet_ids
    security_group_ids  = aws_security_group.vpc_endpoints[*].id
    tags                = merge(var.tags, { Name = "${var.name}-secretsmanager-endpoint" })
}

resource "aws_cloudwatch_log_group" "flow_logs" {
    count = var.enable_flow_logs ? 1 : 0

    name              = "/aws/vpc/${var.name}/flow-logs"
    retention_in_days = var.flow_logs_retention_days
    kms_key_id        = var.kms_key_id
    tags              = var.tags
}

resource "aws_iam_role" "flow_logs" {
    count = var.enable_flow_logs ? 1 : 0

    name = "${var.name}-flow-logs-role"
    tags = var.tags

    assume_role_policy = jsonencode({
        Version = "2012-10-17"
        Statement = [{
            Effect    = "Allow"
            Principal = { Service = "vpc-flow-logs.amazonaws.com" }
            Action    = "sts:AssumeRole"
        }]
    })
}

resource "aws_iam_role_policy" "flow_logs" {
    count = var.enable_flow_logs ? 1 : 0

    name = "${var.name}-flow-logs-policy"
    role = aws_iam_role.flow_logs[count.index].id

    policy = jsonencode({
        Version = "2012-10-17"
        Statement = [{
            Effect = "Allow"
            Action = [
                "logs:CreateLogStream",
                "logs:PutLogEvents",
                "logs:DescribeLogStreams"
            ]
            Resource = [
                aws_cloudwatch_log_group.flow_logs[count.index].arn,
                "${aws_cloudwatch_log_group.flow_logs[count.index].arn}:*"
            ]
        }]
    })
}

resource "aws_flow_log" "this" {
    count = var.enable_flow_logs ? 1 : 0

    vpc_id                   = aws_vpc.this.id
    iam_role_arn             = aws_iam_role.flow_logs[count.index].arn
    log_destination          = aws_cloudwatch_log_group.flow_logs[count.index].arn
    log_destination_type     = "cloud-watch-logs"
    traffic_type             = "ALL"
    max_aggregation_interval = 60
    tags                     = merge(var.tags, { Name = "${var.name}-flow-logs" })
}
