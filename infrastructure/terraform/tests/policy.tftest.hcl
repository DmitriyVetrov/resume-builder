# INF-01 TT-08 and the states read by tests/infrastructure/test_terraform_demo.py (DD-INF-17). Mocked providers only:
# nothing here reaches Azure, Entra, Atlas or GitHub.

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
        fqdn          = "public.calmriver-1a2b3c4d.germanywestcentral.azurecontainerapps.io"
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

run "acs" {
  command = apply

  variables {
    email_mode = "acs"
    # INF-04 review R1: the operator (also the caller here) and the workflow's identity own the SMTP application.
    entra_owner_ids = ["22222222-2222-4222-8222-222222222222", "99999999-9999-4999-8999-999999999999"]
  }

  assert {
    condition     = try(output.public_origin, null) == "https://public.calmriver-1a2b3c4d.germanywestcentral.azurecontainerapps.io"
    error_message = "The public origin is not https://public.<environment default domain> (DD-INF-05)."
  }

  assert {
    condition     = try(output.email.smtp_host, null) == "smtp.azurecomm.net" && try(output.email.smtp_port, null) == 587
    error_message = "ACS mode does not send through smtp.azurecomm.net:587."
  }

  assert {
    condition     = try(output.email.sender, null) == "DoNotReply@abcd1234.azurecomm.net"
    error_message = "ACS mode does not send as DoNotReply@<Azure-managed domain>."
  }

  assert {
    condition     = try(output.resource_group_name, null) == "demo-demo" && try(output.key_vault_name, null) == "demo-vault"
    error_message = "The group or vault name does not follow <prefix>-demo / <prefix>-vault."
  }
}

run "smtp" {
  command = apply

  variables {
    email_mode    = "smtp"
    smtp_host     = "smtp.example.invalid"
    smtp_port     = 2525
    smtp_username = "demo-user"
    smtp_password = "placeholder-not-a-secret"
    smtp_sender   = "demo@example.invalid"
  }

  assert {
    condition     = try(output.email.smtp_host, null) == "smtp.example.invalid" && try(output.email.smtp_port, null) == 2525
    error_message = "SMTP mode does not use the SMTP inputs."
  }

  assert {
    condition     = try(output.email.sender, null) == "demo@example.invalid"
    error_message = "SMTP mode does not send as smtp_sender."
  }
}
