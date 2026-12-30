terraform {
    required_version = ">= 1.15.4"

    required_providers {
        aws = {
            source  = "hashicorp/aws"
            version = "~> 6.74"
        }
        random = {
            source  = "hashicorp/random"
            version = "~> 3.9"
        }
    }
}
