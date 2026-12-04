# INF-01 inputs. Non-secret values go in terraform.tfvars (git-ignored; start from terraform.tfvars.example). Secrets
# come from the environment (TF_VAR_smtp_password, TF_VAR_anthropic_api_key) and never from a committed file. The image
# digests are written by scripts/demo/up.sh to images.auto.tfvars.json (git-ignored).

variable "subscription_id" {
  description = "Azure subscription that holds the demo stand (az account show --query id)."
  type        = string

  validation {
    condition     = can(regex("^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$", var.subscription_id))
    error_message = "subscription_id must be a subscription GUID."
  }
}

variable "prefix" {
  description = "3-11 lowercase letters; names every resource (<prefix>-demo, <prefix>-vault, <prefix>store, ...). Storage and vault names are global, so pick something unusual."
  type        = string

  validation {
    condition     = can(regex("^[a-z]{3,11}$", var.prefix))
    error_message = "prefix must be 3-11 lowercase letters (no digits or hyphens): it becomes the storage account <prefix>store."
  }
}

variable "github_owner" {
  description = "GitHub user that owns the GHCR packages ghcr.io/<github_owner>/resumiser-api and -web, in lowercase."
  type        = string

  validation {
    condition     = can(regex("^[a-z0-9]([a-z0-9-]{0,37}[a-z0-9])?$", var.github_owner))
    error_message = "github_owner must be the GitHub user name in lowercase (image references are lowercase)."
  }
}

variable "alert_email" {
  description = "Receives the budget notifications."
  type        = string

  validation {
    condition     = can(regex("^[^@[:space:]]+@[^@[:space:]]+\\.[^@[:space:]]+$", var.alert_email))
    error_message = "alert_email must be an e-mail address."
  }
}

variable "atlas_org_id" {
  description = "MongoDB Atlas organisation ID (24 hex characters, Organization Settings). The API key comes from the environment."
  type        = string

  validation {
    condition     = can(regex("^[0-9a-f]{24}$", var.atlas_org_id))
    error_message = "atlas_org_id must be the 24-character Atlas organisation ID."
  }
}

variable "location" {
  description = "Region of every Azure resource (ADR-012: EU only). swedencentral is allowed by the Azure for Students region policy (INF-03); germanywestcentral is the original owner profile."
  type        = string
  default     = "swedencentral"

  validation {
    condition     = contains(["swedencentral", "germanywestcentral"], var.location)
    error_message = "The demo profile runs in swedencentral or germanywestcentral only."
  }
}

variable "atlas_region" {
  description = "Atlas region of the free M0 cluster. Atlas offers M0 on Azure in the EU only in EUROPE_WEST (Netherlands) and EUROPE_NORTH (Ireland) (DD-INF-03)."
  type        = string
  default     = "EUROPE_WEST"

  validation {
    condition     = contains(["EUROPE_WEST", "EUROPE_NORTH"], var.atlas_region)
    error_message = "atlas_region must be EUROPE_WEST or EUROPE_NORTH: the EU regions where Atlas offers M0 on Azure."
  }
}

variable "budget_amount" {
  description = "Monthly budget of the resource group, in the subscription's billing currency; e-mails at 50 % and 100 %."
  type        = number
  default     = 10

  validation {
    condition     = var.budget_amount > 0
    error_message = "budget_amount must be greater than 0."
  }
}

variable "email_mode" {
  description = "acs: Azure Communication Services with an Azure-managed domain. smtp: any external SMTP server (the smtp_* inputs)."
  type        = string
  default     = "acs"

  validation {
    condition     = contains(["acs", "smtp"], var.email_mode)
    error_message = "email_mode must be acs or smtp."
  }
}

variable "smtp_host" {
  description = "email_mode = smtp: SMTP server host name (STARTTLS)."
  type        = string
  default     = ""

  validation {
    condition     = var.email_mode != "smtp" || length(trimspace(var.smtp_host)) > 0
    error_message = "email_mode = smtp needs smtp_host."
  }
}

variable "smtp_port" {
  description = "email_mode = smtp: SMTP port (587 with STARTTLS)."
  type        = number
  default     = 587

  validation {
    condition     = var.smtp_port >= 1 && var.smtp_port <= 65535 && floor(var.smtp_port) == var.smtp_port
    error_message = "smtp_port must be a port number."
  }
}

variable "smtp_username" {
  description = "email_mode = smtp: SMTP user name."
  type        = string
  default     = ""

  validation {
    condition     = var.email_mode != "smtp" || length(trimspace(var.smtp_username)) > 0
    error_message = "email_mode = smtp needs smtp_username."
  }
}

variable "smtp_password" {
  description = "email_mode = smtp: SMTP password. Set it as TF_VAR_smtp_password, never in a file."
  type        = string
  default     = ""
  sensitive   = true

  validation {
    condition     = var.email_mode != "smtp" || length(var.smtp_password) > 0
    error_message = "email_mode = smtp needs smtp_password (TF_VAR_smtp_password)."
  }
}

variable "smtp_sender" {
  description = "email_mode = smtp: the From address the server accepts."
  type        = string
  default     = ""

  validation {
    condition     = var.email_mode != "smtp" || can(regex("^[^@[:space:]]+@[^@[:space:]]+\\.[^@[:space:]]+$", var.smtp_sender))
    error_message = "email_mode = smtp needs smtp_sender, an e-mail address."
  }
}

variable "anthropic_api_key" {
  description = "Optional key for CV import (ADR-055). Empty stores the placeholder \"disabled\": the API starts and import fails. Set it as TF_VAR_anthropic_api_key."
  type        = string
  default     = ""
  sensitive   = true
}

variable "api_image" {
  description = "Set by scripts/demo/up.sh: ghcr.io/<github_owner>/resumiser-api@sha256:<digest>."
  type        = string
  default     = null

  validation {
    condition     = var.api_image == null || can(regex("^ghcr\\.io/${lower(var.github_owner)}/resumiser-api@sha256:[0-9a-f]{64}$", var.api_image))
    error_message = "api_image must be ghcr.io/<github_owner>/resumiser-api@sha256:<64 hex>: the demo deploys by digest (ADR-058)."
  }
}

variable "web_image" {
  description = "Set by scripts/demo/up.sh: ghcr.io/<github_owner>/resumiser-web@sha256:<digest>."
  type        = string
  default     = null

  validation {
    condition     = var.web_image == null || can(regex("^ghcr\\.io/${lower(var.github_owner)}/resumiser-web@sha256:[0-9a-f]{64}$", var.web_image))
    error_message = "web_image must be ghcr.io/<github_owner>/resumiser-web@sha256:<64 hex>: the demo deploys by digest (ADR-058)."
  }
}

variable "entra_owner_ids" {
  description = "INF-04: object IDs that also own the ACS SMTP application and its service principal, besides whoever applies: the owner and the GitHub workflow's identity (set by scripts/demo/bootstrap.sh), so either can update or delete it."
  type        = list(string)
  default     = []

  validation {
    condition     = alltrue([for id in var.entra_owner_ids : can(regex("^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$", id))])
    error_message = "entra_owner_ids must be Entra object IDs (lowercase GUIDs)."
  }
}
