# The selected environment supplies the bucket, key, region and locking options
# at initialization. The workload may run in a different region.
terraform {
    backend "s3" {}
}
