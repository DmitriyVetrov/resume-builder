# INF-01 (ADR-058): the disposable demo stand. Production stays infrastructure/azure/main.bicep (ADR-057).
terraform {
  required_version = ">= 1.11.0" # write-only sensitive_body of the azapi environment (DD-INF4-18)

  required_providers {
    azurerm = {
      source  = "hashicorp/azurerm"
      version = "= 4.81.0"
    }
    azapi = {
      source  = "Azure/azapi"
      version = "= 2.14.0"
    }
    azuread = {
      source  = "hashicorp/azuread"
      version = "= 3.10.0"
    }
    mongodbatlas = {
      source  = "mongodb/mongodbatlas"
      version = "= 2.22.0"
    }
    random = {
      source  = "hashicorp/random"
      version = "= 3.9.1"
    }
    time = {
      source  = "hashicorp/time"
      version = "= 0.14.2"
    }
  }

  # INF-04 (ADR-058 Amendment 3): one remote state for the workstation and GitHub Actions, in a storage account that
  # scripts/demo/bootstrap.sh creates outside this module. It holds generated secrets (README). Partial configuration:
  # resource group, account, container and key come from backend.hcl (git-ignored), written by bootstrap.sh or, in
  # the workflow, by scripts/demo/ci.sh.
  backend "azurerm" {
    use_azuread_auth = true
  }
}
