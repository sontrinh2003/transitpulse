module "eks" {
  source  = "terraform-aws-modules/eks/aws"
  version = "21.31.0"

  name               = "transitpulse"
  kubernetes_version = "1.37"

  vpc_id     = module.vpc.vpc_id
  subnet_ids = module.vpc.public_subnets

  endpoint_public_access                   = true # kubectl from your PC; still needs AWS sign-in
  enable_cluster_creator_admin_permissions = true # you can administer the cluster you create

  addons = {
    vpc-cni                = { before_compute = true } # Pod networking, needed before nodes join
    eks-pod-identity-agent = { before_compute = true }
    kube-proxy             = {}
    coredns                = {}
  }

  eks_managed_node_groups = {
    default = {
      instance_types = ["c7i-flex.large"] # 2 vCPU, 4 GiB each
      min_size       = 2
      max_size       = 2
      desired_size   = 2
    }
  }
}

output "cluster_name" {
  value = module.eks.cluster_name
}
