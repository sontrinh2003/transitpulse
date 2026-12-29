resource "random_password" "db" {
  length  = 32
  special = false
}

resource "aws_security_group" "db" {
  name   = "transitpulse-db"
  vpc_id = module.vpc.vpc_id

  ingress {
    description = "Postgres from inside the VPC only"
    from_port   = 5432
    to_port     = 5432
    protocol    = "tcp"
    cidr_blocks = [module.vpc.vpc_cidr_block]
  }
}

resource "aws_db_instance" "postgres" {
  identifier     = "transitpulse"
  engine         = "postgres"
  engine_version = "17"
  instance_class = "db.t4g.micro"

  allocated_storage = 20
  storage_type      = "gp3"
  storage_encrypted = true

  db_name  = "transitpulse"
  username = "transitpulse"
  password = random_password.db.result

  db_subnet_group_name   = module.vpc.database_subnet_group_name
  vpc_security_group_ids = [aws_security_group.db.id]
  publicly_accessible    = false

  backup_retention_period = 1
  skip_final_snapshot     = true # learning environment: no snapshot when destroyed
  apply_immediately       = true
}

output "db_endpoint" {
  value = aws_db_instance.postgres.address
}

output "db_password" {
  value     = random_password.db.result
  sensitive = true
}
