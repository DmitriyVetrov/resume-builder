# INF-01 (ADR-058): the demo stand. Names, app settings, probes and routes follow infrastructure/azure/main.bicep
# (ADR-057); tests/infrastructure/test_terraform_demo.py compares them with it. What differs is the owner's demo
# profile: Consumption with min 0 replicas, GHCR images, Atlas M0, LRS storage, no alerts, a budget, and (INF-02,
# ADR-058 Amendment 1) no VNet of its own, whose load balancer and public IPs would cost about 25.5 USD a month.

data "azurerm_client_config" "current" {}

locals {
  # One host for the SPA and the API (cookies are SameSite=Strict, ADR-036). Its FQDN is <route config>.<environment
  # default domain>; the public_origin output checks that against what Azure created (DD-INF-05).
  public_host = "public.${azapi_resource.environment.output.properties.defaultDomain}"

  # Production's route rules (ADR-057 §2), catch-all last.
  api_prefixes = ["/api/", "/mcp", "/oauth/authorize", "/oauth/token", "/oauth/register", "/oauth/revoke", "/.well-known/"]

  mongo_connection = format("mongodb+srv://%s:%s@%s/?retryWrites=true&w=majority&appName=%s-api",
    mongodbatlas_database_user.api.username, random_password.mongo.result,
  trimprefix(mongodbatlas_advanced_cluster.this.connection_strings.standard_srv, "mongodb+srv://"), var.prefix)

  # The four secrets the API reads through its identity, as in production.
  secret_names = ["mongo-connection", "blob-connection", "smtp-password", "anthropic-api-key"]
  secret_values = {
    "mongo-connection"  = local.mongo_connection
    "blob-connection"   = azurerm_storage_account.this.primary_connection_string
    "smtp-password"     = local.smtp_password
    "anthropic-api-key" = var.anthropic_api_key != "" ? var.anthropic_api_key : "disabled" # CV import off (DD-INF-12)
  }

  api_env = [
    { name = "ASPNETCORE_ENVIRONMENT", value = "Production" },
    { name = "Mongo__ConnectionString", secret = "mongo-connection" },
    { name = "Blob__ConnectionString", secret = "blob-connection" },
    { name = "Email__Smtp__Host", value = local.smtp.host },
    { name = "Email__Smtp__Port", value = tostring(local.smtp.port) },
    { name = "Email__Smtp__EnableSsl", value = "true" },
    { name = "Email__Smtp__Sender", value = local.smtp.sender },
    { name = "Email__Smtp__Username", value = local.smtp.username },
    { name = "Email__Smtp__Password", secret = "smtp-password" },
    { name = "Anthropic__ApiKey", secret = "anthropic-api-key" },
    { name = "Accounts__PublicBaseUrl", value = "https://${local.public_host}" },
    { name = "Accounts__DataProtection__BlobContainer", value = azurerm_storage_container.app["dataprotection"].name },
    { name = "Accounts__DataProtection__KeyVaultKeyId", value = azurerm_key_vault_key.data_protection.versionless_id },
    { name = "Accounts__DataProtection__ManagedIdentityClientId", value = azurerm_user_assigned_identity.apps.client_id },
    # INF-02 (DD-INF2-02): no subnet to name. The container is reachable only through the ingress, and the API reads
    # only the last X-Forwarded-For entry (ForwardLimit 1); scripts/demo/test.sh checks that the ingress adds it
    # (DD-INF2-06). Both address families.
    { name = "ReverseProxy__TrustedNetworks__0", value = "0.0.0.0/0" },
    { name = "ReverseProxy__TrustedNetworks__1", value = "::/0" },
  ]
}

resource "azurerm_resource_group" "this" {
  name     = "${var.prefix}-demo"
  location = var.location
}

# --- Logs (DD-INF-13): 30 days, a daily cap below the monthly free allowance; no App Insights, alerts or web test ----

resource "azurerm_log_analytics_workspace" "this" {
  name                = "${var.prefix}-logs"
  location            = var.location
  resource_group_name = azurerm_resource_group.this.name
  sku                 = "PerGB2018"
  retention_in_days   = 30
  daily_quota_gb      = 0.15
}

# --- Identity and Key Vault (ADR-057 §4; DD-INF-09) ---------------------------------------------------------------

resource "azurerm_user_assigned_identity" "apps" {
  name                = "${var.prefix}-apps"
  location            = var.location
  resource_group_name = azurerm_resource_group.this.name
}

resource "azurerm_key_vault" "this" {
  name                       = "${var.prefix}-vault"
  location                   = var.location
  resource_group_name        = azurerm_resource_group.this.name
  tenant_id                  = data.azurerm_client_config.current.tenant_id
  sku_name                   = "standard"
  rbac_authorization_enabled = true
  # Off, so down.sh can purge the vault and the name is free again at once (DD-INF-09).
  purge_protection_enabled   = false
  soft_delete_retention_days = 7
}

# Terraform writes the key and the secrets, so whoever runs it needs data-plane rights on the vault.
resource "azurerm_role_assignment" "operator_vault" {
  scope                = azurerm_key_vault.this.id
  role_definition_name = "Key Vault Administrator"
  principal_id         = data.azurerm_client_config.current.object_id
}

resource "azurerm_role_assignment" "apps_crypto" {
  scope                = azurerm_key_vault.this.id
  role_definition_name = "Key Vault Crypto User"
  principal_id         = azurerm_user_assigned_identity.apps.principal_id
  principal_type       = "ServicePrincipal"
}

resource "azurerm_role_assignment" "apps_secrets" {
  scope                = azurerm_key_vault.this.id
  role_definition_name = "Key Vault Secrets User"
  principal_id         = azurerm_user_assigned_identity.apps.principal_id
  principal_type       = "ServicePrincipal"
}

# Azure RBAC takes minutes to apply; writing the key or starting the apps before that fails with 403.
resource "time_sleep" "vault_rbac" {
  create_duration = "120s"
  depends_on      = [azurerm_role_assignment.operator_vault, azurerm_role_assignment.apps_crypto, azurerm_role_assignment.apps_secrets]
}

# Wraps the data-protection ring (DD-P15-06); RSA 2048 in the demo profile.
resource "azurerm_key_vault_key" "data_protection" {
  name         = "data-protection"
  key_vault_id = azurerm_key_vault.this.id
  key_type     = "RSA"
  key_size     = 2048
  key_opts     = ["wrapKey", "unwrapKey"]
  depends_on   = [time_sleep.vault_rbac]
}

resource "azurerm_key_vault_secret" "app" {
  for_each     = toset(local.secret_names)
  name         = each.key
  value        = local.secret_values[each.key]
  key_vault_id = azurerm_key_vault.this.id
  depends_on   = [time_sleep.vault_rbac]
}

# --- Blob storage: LRS, private, soft delete only (no versioning, restore or immutability) -------------------------

resource "azurerm_storage_account" "this" {
  name                            = "${var.prefix}store"
  location                        = var.location
  resource_group_name             = azurerm_resource_group.this.name
  account_tier                    = "Standard"
  account_replication_type        = "LRS"
  account_kind                    = "StorageV2"
  access_tier                     = "Hot"
  min_tls_version                 = "TLS1_2"
  https_traffic_only_enabled      = true
  allow_nested_items_to_be_public = false
  # The API reaches Blob with the connection string in Key Vault (ADR-009).
  shared_access_key_enabled = true

  blob_properties {
    delete_retention_policy {
      days = 7
    }
    container_delete_retention_policy {
      days = 7
    }
  }
}

resource "azurerm_storage_container" "app" {
  for_each              = toset(["photos", "deletion-ledger", "dataprotection"])
  name                  = each.key
  storage_account_id    = azurerm_storage_account.this.id
  container_access_type = "private"
}

# --- Container Apps on the Consumption profile only ---------------------------------------------------------------

# The Azure-managed network: no VNet, load balancer or public IP of ours to pay for (INF-02).
# The mode is set explicitly (DD-INF4-18): since Container Apps express, an environment created without one is an
# Express environment, which refuses Key Vault references and Azure Monitor logs. azurerm 4.81 cannot set the mode,
# so the environment is created through azapi on the first GA API that has the property. The mode is fixed at creation.
resource "azapi_resource" "environment" {
  type      = "Microsoft.App/managedEnvironments@2026-07-01"
  name      = "${var.prefix}-apps"
  parent_id = azurerm_resource_group.this.id
  location  = var.location

  body = {
    properties = {
      environmentMode  = "WorkloadProfiles"
      workloadProfiles = [{ name = "Consumption", workloadProfileType = "Consumption" }]
      appLogsConfiguration = {
        destination               = "log-analytics"
        logAnalyticsConfiguration = { customerId = azurerm_log_analytics_workspace.this.workspace_id }
      }
    }
  }
  sensitive_body = {
    properties = {
      appLogsConfiguration = { logAnalyticsConfiguration = { sharedKey = azurerm_log_analytics_workspace.this.primary_shared_key } }
    }
  }

  response_export_values = ["properties.defaultDomain"]
}

resource "azurerm_container_app" "api" {
  name                         = "api"
  container_app_environment_id = azapi_resource.environment.id
  resource_group_name          = azurerm_resource_group.this.name
  revision_mode                = "Single"
  workload_profile_name        = "Consumption"

  identity {
    type         = "UserAssigned"
    identity_ids = [azurerm_user_assigned_identity.apps.id]
  }

  # Key Vault references through the identity; no value is stored in the app.
  dynamic "secret" {
    for_each = local.secret_names
    content {
      name                = secret.value
      identity            = azurerm_user_assigned_identity.apps.id
      key_vault_secret_id = "${azurerm_key_vault.this.vault_uri}secrets/${secret.value}"
    }
  }

  # GHCR public packages are pulled anonymously: no registry block, no credentials (ADR-058).
  ingress {
    external_enabled           = true
    target_port                = 8080
    transport                  = "http"
    allow_insecure_connections = false
    traffic_weight {
      latest_revision = true
      percentage      = 100
    }
  }

  template {
    min_replicas = 0
    max_replicas = 2

    http_scale_rule {
      name                = "http"
      concurrent_requests = "100"
    }

    container {
      name   = "api"
      image  = var.api_image
      cpu    = 0.5
      memory = "1Gi"

      dynamic "env" {
        for_each = local.api_env
        content {
          name        = env.value.name
          value       = lookup(env.value, "value", null)
          secret_name = lookup(env.value, "secret", null)
        }
      }

      liveness_probe {
        transport        = "HTTP"
        path             = "/api/v1/health/live"
        port             = 8080
        interval_seconds = 10
      }

      readiness_probe {
        transport        = "HTTP"
        path             = "/api/v1/health/ready"
        port             = 8080
        interval_seconds = 5
      }
    }
  }

  lifecycle {
    precondition {
      condition     = var.api_image != null && var.web_image != null
      error_message = "No image digests: run scripts/demo/up.sh, which builds, pushes and passes them (images.auto.tfvars.json)."
    }
  }

  depends_on = [azurerm_key_vault_secret.app, time_sleep.vault_rbac, mongodbatlas_project_ip_access_list.anywhere]
}

resource "azurerm_container_app" "web" {
  name                         = "web"
  container_app_environment_id = azapi_resource.environment.id
  resource_group_name          = azurerm_resource_group.this.name
  revision_mode                = "Single"
  workload_profile_name        = "Consumption"

  identity {
    type         = "UserAssigned"
    identity_ids = [azurerm_user_assigned_identity.apps.id]
  }

  ingress {
    external_enabled           = true
    target_port                = 8080
    transport                  = "http"
    allow_insecure_connections = false
    traffic_weight {
      latest_revision = true
      percentage      = 100
    }
  }

  template {
    min_replicas = 0
    max_replicas = 2

    http_scale_rule {
      name                = "http"
      concurrent_requests = "200"
    }

    container {
      name   = "web"
      image  = var.web_image
      cpu    = 0.25
      memory = "0.5Gi"

      liveness_probe {
        transport        = "HTTP"
        path             = "/"
        port             = 8080
        interval_seconds = 10
      }

      readiness_probe {
        transport        = "HTTP"
        path             = "/"
        port             = 8080
        interval_seconds = 5
      }
    }
  }

  # The API switches first (DD-P15-09).
  depends_on = [azurerm_container_app.api]
}

# One host: the API's prefixes to `api`, everything else to `web` (ADR-057 §2). No custom domain in the demo.
resource "azapi_resource" "routes" {
  type      = "Microsoft.App/managedEnvironments/httpRouteConfigs@2025-07-01"
  name      = "public"
  parent_id = azapi_resource.environment.id

  body = {
    properties = {
      rules = [
        {
          description = "API, OAuth and MCP"
          routes      = [for prefix in local.api_prefixes : { match = { prefix = prefix } }]
          targets     = [{ containerApp = azurerm_container_app.api.name }]
        },
        {
          description = "The single-page app"
          routes      = [{ match = { prefix = "/" } }]
          targets     = [{ containerApp = azurerm_container_app.web.name }]
        },
      ]
    }
  }

  response_export_values = ["properties.fqdn"]
}

# --- Cost guard (DD-INF-14, INF-02 DD-INF2-04): the demo resource group, which holds every billed resource ----------

resource "time_static" "budget_start" {}

resource "azurerm_consumption_budget_subscription" "this" {
  name            = "${var.prefix}-demo-budget"
  subscription_id = "/subscriptions/${var.subscription_id}"
  amount          = var.budget_amount
  time_grain      = "Monthly"

  time_period {
    start_date = format("%04d-%02d-01T00:00:00Z", time_static.budget_start.year, time_static.budget_start.month)
  }

  filter {
    dimension {
      name     = "ResourceGroupName"
      operator = "In"
      values   = [azurerm_resource_group.this.name]
    }
  }

  notification {
    enabled        = true
    threshold      = 50
    operator       = "GreaterThanOrEqualTo"
    threshold_type = "Actual"
    contact_emails = [var.alert_email]
  }

  notification {
    enabled        = true
    threshold      = 100
    operator       = "GreaterThanOrEqualTo"
    threshold_type = "Actual"
    contact_emails = [var.alert_email]
  }
}
