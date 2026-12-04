# INF-01 (DD-INF-11): the API's SMTP settings. email_mode = "acs" creates Azure Communication Services with an
# Azure-managed domain and an Entra application that authenticates to smtp.azurecomm.net; email_mode = "smtp" uses an
# external server from the inputs and creates nothing here. The managed domain sends at most 5 mails a minute and 10
# an hour, and ACS e-mail may be unavailable on a free-trial subscription (README).

locals {
  acs = var.email_mode == "acs"

  smtp = local.acs ? {
    host     = "smtp.azurecomm.net"
    port     = 587
    username = one(azapi_resource.smtp_username[*].body.properties.username)
    sender   = "DoNotReply@${one(azurerm_email_communication_service_domain.managed[*].from_sender_domain)}"
    } : {
    host     = var.smtp_host
    port     = var.smtp_port
    username = var.smtp_username
    sender   = var.smtp_sender
  }

  smtp_password = local.acs ? one(azuread_application_password.smtp[*].value) : var.smtp_password
}

data "azuread_client_config" "current" {}

locals {
  # INF-04: whoever applies, plus the workstation's and the workflow's identities (bootstrap.sh), so that switching
  # between them never leaves the SMTP application owned by only one of them.
  smtp_owners = sort(distinct(concat([data.azuread_client_config.current.object_id], var.entra_owner_ids)))
}

resource "azurerm_email_communication_service" "this" {
  count               = local.acs ? 1 : 0
  name                = "${var.prefix}-email"
  resource_group_name = azurerm_resource_group.this.name
  data_location       = "Europe"
}

resource "azurerm_email_communication_service_domain" "managed" {
  count                            = local.acs ? 1 : 0
  name                             = "AzureManagedDomain"
  email_service_id                 = azurerm_email_communication_service.this[0].id
  domain_management                = "AzureManaged"
  user_engagement_tracking_enabled = false
}

resource "azurerm_communication_service" "this" {
  count               = local.acs ? 1 : 0
  name                = "${var.prefix}-communication"
  resource_group_name = azurerm_resource_group.this.name
  data_location       = "Europe"
}

resource "azurerm_communication_service_email_domain_association" "this" {
  count                    = local.acs ? 1 : 0
  communication_service_id = azurerm_communication_service.this[0].id
  email_service_domain_id  = azurerm_email_communication_service_domain.managed[0].id
}

# The SMTP identity: the client secret is the SMTP password (Microsoft's SMTP authentication guide).
resource "azuread_application" "smtp" {
  count        = local.acs ? 1 : 0
  display_name = "${var.prefix}-smtp"
  owners       = local.smtp_owners
}

resource "azuread_service_principal" "smtp" {
  count     = local.acs ? 1 : 0
  client_id = azuread_application.smtp[0].client_id
  owners    = local.smtp_owners
}

resource "azuread_application_password" "smtp" {
  count          = local.acs ? 1 : 0
  application_id = azuread_application.smtp[0].id
  display_name   = "resumiser demo SMTP"
}

resource "azurerm_role_assignment" "smtp" {
  count                = local.acs ? 1 : 0
  scope                = azurerm_communication_service.this[0].id
  role_definition_name = "Communication and Email Service Owner"
  principal_id         = azuread_service_principal.smtp[0].object_id
  principal_type       = "ServicePrincipal"
}

resource "random_string" "smtp_username" {
  count   = local.acs ? 1 : 0
  length  = 6
  special = false
  upper   = false
}

# azurerm has no resource for SMTP usernames; 2025-09-01 is a GA version in azapi's bundled schema.
resource "azapi_resource" "smtp_username" {
  count     = local.acs ? 1 : 0
  type      = "Microsoft.Communication/communicationServices/smtpUsernames@2025-09-01"
  name      = "${var.prefix}-smtp"
  parent_id = azurerm_communication_service.this[0].id

  body = {
    properties = {
      username           = "${var.prefix}-smtp-${random_string.smtp_username[0].result}"
      entraApplicationId = azuread_application.smtp[0].client_id
      tenantId           = data.azuread_client_config.current.tenant_id
    }
  }

  depends_on = [azurerm_role_assignment.smtp, azurerm_communication_service_email_domain_association.this]
}
