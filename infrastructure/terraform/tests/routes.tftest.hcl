# INF-01 TT-09 (DD-INF-05): the public URL the API is given is computed from the environment's default domain. If the
# route configuration Azure creates has another FQDN, the apply must fail instead of leaving wrong links in e-mails.

mock_provider "azurerm" {
  mock_data "azurerm_client_config" {
    defaults = {
      tenant_id       = "11111111-1111-4111-8111-111111111111"
      object_id       = "22222222-2222-4222-8222-222222222222"
      client_id       = "33333333-3333-4333-8333-333333333333"
      subscription_id = "00000000-0000-4000-8000-000000000000"
    }
  }
  mock_resource "azurerm_resource_group" {
    defaults = {
      id = "/subscriptions/00000000-0000-4000-8000-000000000000/resourceGroups/demo-demo"
    }
  }
  mock_resource "azurerm_key_vault" {
    defaults = {
      id        = "/subscriptions/00000000-0000-4000-8000-000000000000/resourceGroups/demo-demo/providers/Microsoft.KeyVault/vaults/demo-vault"
      vault_uri = "https://demo-vault.vault.azure.net/"
    }
  }
  mock_resource "azurerm_key_vault_key" {
    defaults = {
      versionless_id = "https://demo-vault.vault.azure.net/keys/data-protection"
    }
  }
  mock_resource "azurerm_user_assigned_identity" {
    defaults = {
      id           = "/subscriptions/00000000-0000-4000-8000-000000000000/resourceGroups/demo-demo/providers/Microsoft.ManagedIdentity/userAssignedIdentities/demo-apps"
      client_id    = "44444444-4444-4444-8444-444444444444"
      principal_id = "55555555-5555-4555-8555-555555555555"
    }
  }
  mock_resource "azurerm_communication_service" {
    defaults = {
      id = "/subscriptions/00000000-0000-4000-8000-000000000000/resourceGroups/demo-demo/providers/Microsoft.Communication/communicationServices/demo-communication"
    }
  }
  mock_resource "azurerm_log_analytics_workspace" {
    defaults = {
      id = "/subscriptions/00000000-0000-4000-8000-000000000000/resourceGroups/demo-demo/providers/Microsoft.OperationalInsights/workspaces/demo-logs"
    }
  }
  mock_resource "azurerm_storage_account" {
    defaults = {
      id = "/subscriptions/00000000-0000-4000-8000-000000000000/resourceGroups/demo-demo/providers/Microsoft.Storage/storageAccounts/demostore"
    }
  }
  mock_resource "azurerm_email_communication_service" {
    defaults = {
      id = "/subscriptions/00000000-0000-4000-8000-000000000000/resourceGroups/demo-demo/providers/Microsoft.Communication/emailServices/demo-email"
    }
  }
  mock_resource "azurerm_email_communication_service_domain" {
    defaults = {
      id                 = "/subscriptions/00000000-0000-4000-8000-000000000000/resourceGroups/demo-demo/providers/Microsoft.Communication/emailServices/demo-email/domains/AzureManagedDomain"
      from_sender_domain = "abcd1234.azurecomm.net"
    }
  }
}

mock_provider "azapi" {
  # Every azapi resource gets these values; the environment (DD-INF4-18) reads the ID and default domain, the route
  # configuration the FQDN.
  mock_resource "azapi_resource" {
    defaults = {
      id = "/subscriptions/00000000-0000-4000-8000-000000000000/resourceGroups/demo-demo/providers/Microsoft.App/managedEnvironments/demo-apps"
      output = { properties = {
        fqdn          = "public.another-domain.germanywestcentral.azurecontainerapps.io"
        defaultDomain = "calmriver-1a2b3c4d.germanywestcentral.azurecontainerapps.io"
      } }
    }
  }
}

mock_provider "azuread" {
  mock_data "azuread_client_config" {
    defaults = {
      tenant_id = "11111111-1111-4111-8111-111111111111"
      object_id = "22222222-2222-4222-8222-222222222222"
    }
  }
  mock_resource "azuread_application" {
    defaults = {
      id        = "/applications/77777777-7777-4777-8777-777777777777"
      client_id = "66666666-6666-4666-8666-666666666666"
    }
  }
}

mock_provider "mongodbatlas" {
  mock_resource "mongodbatlas_advanced_cluster" {
    defaults = {
      connection_strings = { standard_srv = "mongodb+srv://demo-m0.abcde.mongodb.net" }
    }
  }
}

mock_provider "random" {}

mock_provider "time" {
  mock_resource "time_static" {
    defaults = {
      rfc3339 = "2026-12-02T10:00:00Z"
      year    = 2026
      month   = 12
    }
  }
}

variables {
  subscription_id = "00000000-0000-4000-8000-000000000000"
  prefix          = "demo"
  github_owner    = "octo-owner"
  alert_email     = "owner@example.invalid"
  atlas_org_id    = "0123456789abcdef01234567"
  api_image       = "ghcr.io/octo-owner/resumiser-api@sha256:1111111111111111111111111111111111111111111111111111111111111111"
  web_image       = "ghcr.io/octo-owner/resumiser-web@sha256:2222222222222222222222222222222222222222222222222222222222222222"
}

run "fqdn_mismatch" {
  command = apply

  expect_failures = [output.public_origin]
}
