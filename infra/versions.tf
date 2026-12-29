terraform {
  required_version = ">= 1.17"
  required_providers {
    aws = {
      source  = "hashicorp/aws"
      version = "~> 6.75"
    }
    random = {
      source  = "hashicorp/random"
      version = "~> 3.7"
    }
  }

  backend "s3" {
    key          = "transitpulse/terraform.tfstate"
    region       = "ap-southeast-2"
    profile      = "terraform"
    use_lockfile = true # a lock file in S3 stops two applies running at once
    encrypt      = true
  }
}

provider "aws" {
  region  = "ap-southeast-2"
  profile = "terraform"
  default_tags {
    tags = {
      Project   = "transitpulse"
      ManagedBy = "terraform"
    }
  }
}
