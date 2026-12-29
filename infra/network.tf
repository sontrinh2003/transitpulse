data "aws_availability_zones" "available" {
  state = "available"
}

module "vpc" {
  source  = "terraform-aws-modules/vpc/aws"
  version = "6.9.0"

  name = "transitpulse"
  cidr = "10.0.0.0/16"

  azs              = slice(data.aws_availability_zones.available.names, 0, 2)
  public_subnets   = ["10.0.0.0/20", "10.0.16.0/20"]  # EKS nodes
  database_subnets = ["10.0.64.0/24", "10.0.65.0/24"] # RDS, no route to the internet

  enable_nat_gateway      = false # saves about US$0.06 an hour plus data charges
  map_public_ip_on_launch = true  # nodes reach GHCR and PTV directly

  public_subnet_tags = {
    "kubernetes.io/role/elb" = 1 # lets Kubernetes put load balancers here
  }
}
