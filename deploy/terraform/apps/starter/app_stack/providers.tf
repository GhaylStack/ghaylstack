provider "aws" {
    region = var.region

    default_tags {
        tags = merge(
            {
                Environment = var.environment
                Project     = "dotnet-starter-kit"
                ManagedBy   = "terraform"
            },
            (var.owner == null) ? {} : { Owner = var.owner }
        )
    }
}
