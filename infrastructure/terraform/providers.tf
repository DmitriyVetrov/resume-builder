provider "azurerm" {
  subscription_id = var.subscription_id
  # Beyond azurerm's core set, so a fresh subscription needs no manual registration (DD-INF-20).
  resource_providers_to_register = ["Microsoft.App", "Microsoft.Communication", "Microsoft.Consumption", "Microsoft.OperationalInsights"]

  features {
    key_vault {
      # down.sh frees the vault name at once (DD-INF-09); a vault left soft-deleted by an earlier run is recovered.
      purge_soft_delete_on_destroy    = true
      recover_soft_deleted_key_vaults = true
    }
    resource_group {
      # The stand is disposable: destroy removes the group even if something was added by hand (DD-INF-16).
      prevent_deletion_if_contains_resources = false
    }
    log_analytics_workspace {
      permanently_delete_on_destroy = true
    }
  }
}

provider "azapi" {}

provider "azuread" {}

# Credentials from the environment: MONGODB_ATLAS_PUBLIC_API_KEY / MONGODB_ATLAS_PRIVATE_API_KEY (the provider also
# reads the older MONGODB_ATLAS_PUBLIC_KEY / MONGODB_ATLAS_PRIVATE_KEY), or a service account in
# MONGODB_ATLAS_CLIENT_ID / MONGODB_ATLAS_CLIENT_SECRET.
provider "mongodbatlas" {}
