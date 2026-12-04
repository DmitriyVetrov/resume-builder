# INF-01: the free Atlas M0 cluster (DD-INF-03, DD-INF-04). One M0 per project; Atlas pauses it after 30 days without
# a connection (README, Troubleshooting). Credentials come from the environment (providers.tf).

resource "mongodbatlas_project" "this" {
  name   = "${var.prefix}-demo"
  org_id = var.atlas_org_id
}

resource "mongodbatlas_advanced_cluster" "this" {
  project_id                     = mongodbatlas_project.this.id
  name                           = "${var.prefix}-m0"
  cluster_type                   = "REPLICASET"
  termination_protection_enabled = false

  replication_specs = [
    {
      region_configs = [
        {
          provider_name         = "TENANT"
          backing_provider_name = "AZURE"
          region_name           = var.atlas_region
          priority              = 7
          electable_specs = {
            instance_size = "M0"
          }
        }
      ]
    }
  ]
}

# Container Apps on Consumption have no fixed outbound address; the database user's long random password is the
# control (owner decision; production uses a private endpoint instead).
resource "mongodbatlas_project_ip_access_list" "anywhere" {
  project_id = mongodbatlas_project.this.id
  cidr_block = "0.0.0.0/0"
  comment    = "Resumiser demo: Container Apps Consumption has no fixed egress IP (ADR-058)"
}

# Alphanumeric, so the connection string needs no escaping.
resource "random_password" "mongo" {
  length  = 32
  special = false
}

resource "mongodbatlas_database_user" "api" {
  project_id         = mongodbatlas_project.this.id
  username           = "${var.prefix}-api"
  password           = random_password.mongo.result
  auth_database_name = "admin"

  roles {
    role_name     = "readWrite"
    database_name = "resumebuilder"
  }

  scopes {
    name = mongodbatlas_advanced_cluster.this.name
    type = "CLUSTER"
  }
}
