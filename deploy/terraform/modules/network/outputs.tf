output "vpc_id" {
    description = "ID of the network VPC."
    value       = aws_vpc.this.id
}

output "vpc_arn" {
    description = "ARN of the network VPC."
    value       = aws_vpc.this.arn
}

output "vpc_cidr_block" {
    description = "Primary CIDR assigned to the VPC."
    value       = aws_vpc.this.cidr_block
}

output "public_subnet_ids" {
    description = "Public subnet IDs in lexical key order."
    value       = values(aws_subnet.public)[*].id
}

output "private_subnet_ids" {
    description = "Private subnet IDs in lexical key order."
    value       = values(aws_subnet.private)[*].id
}

output "public_subnets" {
    description = "Public subnet resources indexed by the caller's keys."
    value       = aws_subnet.public
}

output "private_subnets" {
    description = "Private subnet resources indexed by the caller's keys."
    value       = aws_subnet.private
}

output "nat_gateway_ids" {
    description = "NAT gateway IDs in lexical key order, empty when NAT is disabled."
    value       = values(aws_nat_gateway.this)[*].id
}

output "internet_gateway_id" {
    description = "Internet gateway used by all public subnets."
    value       = aws_internet_gateway.this.id
}

output "public_route_table_id" {
    description = "ID of the shared public route table."
    value       = aws_route_table.public.id
}

output "private_route_table_ids" {
    description = "Private table IDs by subnet key or by the single key for shared NAT."
    value       = { for key, table in aws_route_table.private : key => table.id }
}
