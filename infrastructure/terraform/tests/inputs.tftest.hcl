# INF-01 TT-01 to TT-07: every invalid input is rejected at plan time. Mocked providers only.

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

run "valid" {
  command   = plan
  state_key = "valid"
}

run "prefix_short" {
  command   = plan
  state_key = "prefix_short"

  variables {
    prefix = "ab"
  }

  expect_failures = [var.prefix]
}

run "prefix_long" {
  command   = plan
  state_key = "prefix_long"

  variables {
    prefix = "abcdefghijkl"
  }

  expect_failures = [var.prefix]
}

run "prefix_upper" {
  command   = plan
  state_key = "prefix_upper"

  variables {
    prefix = "Demo"
  }

  expect_failures = [var.prefix]
}

run "prefix_digits" {
  command   = plan
  state_key = "prefix_digits"

  variables {
    prefix = "demo1"
  }

  expect_failures = [var.prefix]
}

run "prefix_hyphen" {
  command   = plan
  state_key = "prefix_hyphen"

  variables {
    prefix = "de-mo"
  }

  expect_failures = [var.prefix]
}

# INF-03: the default is the Azure for Students region; Germany West Central stays allowed; Switzerland North is allowed by
# that subscription's policy but is outside the EU/EEA (ADR-012), so it is rejected.
run "location_default" {
  command   = plan
  state_key = "location_default"

  assert {
    condition     = azurerm_resource_group.this.location == "swedencentral"
    error_message = "The default region is not swedencentral."
  }
}

run "location_germany" {
  command   = plan
  state_key = "location_germany"

  variables {
    location = "germanywestcentral"
  }

  assert {
    condition     = azurerm_resource_group.this.location == "germanywestcentral"
    error_message = "germanywestcentral is not accepted."
  }
}

run "location_switzerland" {
  command   = plan
  state_key = "location_switzerland"

  variables {
    location = "switzerlandnorth"
  }

  expect_failures = [var.location]
}

run "location_other" {
  command   = plan
  state_key = "location_other"

  variables {
    location = "westeurope"
  }

  expect_failures = [var.location]
}

run "entra_owner_invalid" {
  command   = plan
  state_key = "entra_owner_invalid"

  variables {
    entra_owner_ids = ["not-an-object-id"]
  }

  expect_failures = [var.entra_owner_ids]
}

run "atlas_region_germany" {
  command   = plan
  state_key = "atlas_region_germany"

  variables {
    atlas_region = "GERMANY_WEST_CENTRAL"
  }

  expect_failures = [var.atlas_region]
}

run "atlas_region_lowercase" {
  command   = plan
  state_key = "atlas_region_lowercase"

  variables {
    atlas_region = "westeurope"
  }

  expect_failures = [var.atlas_region]
}

run "email_mode_unknown" {
  command   = plan
  state_key = "email_mode_unknown"

  variables {
    email_mode = "sendgrid"
  }

  expect_failures = [var.email_mode]
}

run "smtp_missing_host" {
  command   = plan
  state_key = "smtp_missing_host"

  variables {
    email_mode    = "smtp"
    smtp_host     = ""
    smtp_username = "demo-user"
    smtp_password = "placeholder-not-a-secret"
    smtp_sender   = "demo@example.invalid"
  }

  expect_failures = [var.smtp_host]
}

run "smtp_missing_username" {
  command   = plan
  state_key = "smtp_missing_username"

  variables {
    email_mode    = "smtp"
    smtp_host     = "smtp.example.invalid"
    smtp_username = ""
    smtp_password = "placeholder-not-a-secret"
    smtp_sender   = "demo@example.invalid"
  }

  expect_failures = [var.smtp_username]
}

run "smtp_missing_password" {
  command   = plan
  state_key = "smtp_missing_password"

  variables {
    email_mode    = "smtp"
    smtp_host     = "smtp.example.invalid"
    smtp_username = "demo-user"
    smtp_password = ""
    smtp_sender   = "demo@example.invalid"
  }

  expect_failures = [var.smtp_password]
}

run "smtp_missing_sender" {
  command   = plan
  state_key = "smtp_missing_sender"

  variables {
    email_mode    = "smtp"
    smtp_host     = "smtp.example.invalid"
    smtp_username = "demo-user"
    smtp_password = "placeholder-not-a-secret"
    smtp_sender   = ""
  }

  expect_failures = [var.smtp_sender]
}

run "image_tag" {
  command   = plan
  state_key = "image_tag"

  variables {
    api_image = "ghcr.io/octo-owner/resumiser-api:demo"
  }

  expect_failures = [var.api_image]
}

run "image_other_registry" {
  command   = plan
  state_key = "image_other_registry"

  variables {
    api_image = "docker.io/octo-owner/resumiser-api@sha256:1111111111111111111111111111111111111111111111111111111111111111"
  }

  expect_failures = [var.api_image]
}

run "image_other_owner" {
  command   = plan
  state_key = "image_other_owner"

  variables {
    web_image = "ghcr.io/someone-else/resumiser-web@sha256:2222222222222222222222222222222222222222222222222222222222222222"
  }

  expect_failures = [var.web_image]
}

run "image_wrong_app" {
  command   = plan
  state_key = "image_wrong_app"

  variables {
    web_image = "ghcr.io/octo-owner/resumiser-api@sha256:2222222222222222222222222222222222222222222222222222222222222222"
  }

  expect_failures = [var.web_image]
}

run "image_short_digest" {
  command   = plan
  state_key = "image_short_digest"

  variables {
    api_image = "ghcr.io/octo-owner/resumiser-api@sha256:1111"
  }

  expect_failures = [var.api_image]
}

run "budget_zero" {
  command   = plan
  state_key = "budget_zero"

  variables {
    budget_amount = 0
  }

  expect_failures = [var.budget_amount]
}

run "owner_upper" {
  command   = plan
  state_key = "owner_upper"

  variables {
    github_owner = "Octo-Owner"
    api_image    = "ghcr.io/octo-owner/resumiser-api@sha256:1111111111111111111111111111111111111111111111111111111111111111"
  }

  expect_failures = [var.github_owner]
}

run "alert_email_bad" {
  command   = plan
  state_key = "alert_email_bad"

  variables {
    alert_email = "not-an-address"
  }

  expect_failures = [var.alert_email]
}

run "smtp_port_zero" {
  command   = plan
  state_key = "smtp_port_zero"

  variables {
    smtp_port = 0
  }

  expect_failures = [var.smtp_port]
}
