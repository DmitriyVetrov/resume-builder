# No output carries a secret; the connection strings and passwords stay in Key Vault (and in the local state, README).

output "public_origin" {
  description = "The demo's address: the SPA at /, the API at /api/."
  value       = "https://${local.public_host}"

  precondition {
    condition     = try(azapi_resource.routes.output.properties.fqdn, "") == local.public_host
    error_message = "The route configuration's FQDN is not public.<environment default domain>, so Accounts__PublicBaseUrl is wrong. Set it from the route FQDN instead (DD-INF-05)."
  }
}

output "resource_group_name" {
  value = azurerm_resource_group.this.name
}

output "log_analytics_workspace_id" {
  description = "The workspace (customer) ID; scripts/demo/test.sh reads the API's audit log with it (INF-02)."
  value       = azurerm_log_analytics_workspace.this.workspace_id
}

output "key_vault_name" {
  value = azurerm_key_vault.this.name
}

output "email" {
  description = "Where the API sends mail from (no credentials)."
  value = {
    mode      = var.email_mode
    smtp_host = local.smtp.host
    smtp_port = local.smtp.port
    sender    = local.smtp.sender
  }
}
