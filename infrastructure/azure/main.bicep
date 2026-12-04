// P15 (ADR-033, ADR-057): the production resource group of Resumiser in Germany West Central (ADR-012).
// Carries every setting docs/operations/runbook.md marks for production; tests/infrastructure/test_azure_iac.py asserts
// them on the compiled template. Secrets are never parameters: the blob connection string is written to Key Vault here,
// the rest (Mongo, SMTP, Anthropic) are created in Key Vault at go-live, and the apps read them through their identity.

@description('Region of every regional resource (ADR-012).')
@allowed(['germanywestcentral'])
param location string = 'germanywestcentral'

@description('Short lowercase name prefix for globally unique names (storage account, registry, vault).')
@minLength(3)
@maxLength(11)
param prefix string

@description('The public domain users open; the OAuth issuer and the cookie host (runbook §5a).')
param customDomain string

@description('Who receives the alerts (DD-P15-11).')
param alertEmail string

@description('The verified Azure Communication Services sender domain (ADR-034).')
param senderDomain string

@description('ACS SMTP user name (<resource>.<entra app id>.<tenant id>); the password is the Key Vault secret smtp-password.')
param smtpUsername string

@description('Atlas private endpoint service resource ID, from the Atlas project (ADR-033). Empty in the bootstrap stage, before Atlas exists; the endpoint is created once it is set (DD-P15-42).')
param atlasPrivateLinkServiceId string = ''

@description('API image by registry digest (scripts/release/deploy.sh).')
param apiImage string

@description('Web image by registry digest (scripts/release/deploy.sh).')
param webImage string

@description('The git SHA both images were built from; tags both apps, so a rollout stopped half way is detectable (DD-P15-34).')
@minLength(40)
param release string

@description('False for the first step of the first release: everything but the apps, their route and certificate, so the owner can write the Key Vault secrets the apps read (DD-P15-41).')
param deployApps bool = true

param vnetAddressPrefix string = '10.40.0.0/16'

@description('The Container Apps infrastructure subnet; its range is the only trusted proxy network (runbook §7).')
param infrastructureSubnetPrefix string = '10.40.0.0/23'

param endpointSubnetPrefix string = '10.40.2.0/24'

var appLogs = 'ContainerAppConsoleLogs_CL | where ContainerAppName_s == "api"'

// --- Logs and monitoring (runbook §4, ADR-039 §5: 30 days in the EU) ---------------------------------------------

resource logs 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: '${prefix}-logs'
  location: location
  properties: {
    sku: { name: 'PerGB2018' }
    retentionInDays: 30
  }
}

resource insights 'Microsoft.Insights/components@2020-02-02' = {
  name: '${prefix}-insights'
  location: location
  kind: 'web'
  properties: {
    Application_Type: 'web'
    WorkspaceResourceId: logs.id
    IngestionMode: 'LogAnalytics'
  }
}

// --- Identity, registry, Key Vault (ADR-033, runbook §5) ---------------------------------------------------------

resource identity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: '${prefix}-apps'
  location: location
}

resource registry 'Microsoft.ContainerRegistry/registries@2023-07-01' = {
  name: '${prefix}registry'
  location: location
  sku: { name: 'Standard' }
  properties: {
    adminUserEnabled: false
  }
}

resource vault 'Microsoft.KeyVault/vaults@2023-07-01' = {
  name: '${prefix}-vault'
  location: location
  properties: {
    tenantId: subscription().tenantId
    sku: { family: 'A', name: 'standard' }
    enableRbacAuthorization: true
    enableSoftDelete: true
    softDeleteRetentionInDays: 90
    enablePurgeProtection: true
  }
}

// Wraps the data-protection ring (DD-P15-06).
resource ringKey 'Microsoft.KeyVault/vaults/keys@2023-07-01' = {
  parent: vault
  name: 'data-protection'
  properties: {
    kty: 'RSA'
    keySize: 3072
    keyOps: ['wrapKey', 'unwrapKey']
  }
}

resource blobSecret 'Microsoft.KeyVault/vaults/secrets@2023-07-01' = {
  parent: vault
  name: 'blob-connection'
  properties: {
    value: 'DefaultEndpointsProtocol=https;AccountName=${storage.name};AccountKey=${storage.listKeys().keys[0].value};EndpointSuffix=${environment().suffixes.storage}'
  }
}

// Built-in roles: Key Vault Crypto User, Key Vault Secrets User, AcrPull.
resource cryptoUser 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(vault.id, identity.id, '12338af0-0e69-4776-bea7-57ae8d297424')
  scope: vault
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '12338af0-0e69-4776-bea7-57ae8d297424')
    principalId: identity.properties.principalId
    principalType: 'ServicePrincipal'
  }
}

resource secretsUser 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(vault.id, identity.id, '4633458b-17de-408a-b874-0445c86b69e6')
  scope: vault
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '4633458b-17de-408a-b874-0445c86b69e6')
    principalId: identity.properties.principalId
    principalType: 'ServicePrincipal'
  }
}

resource acrPull 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(registry.id, identity.id, '7f951dda-4ed3-4680-a7ca-43fe172d538d')
  scope: registry
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '7f951dda-4ed3-4680-a7ca-43fe172d538d')
    principalId: identity.properties.principalId
    principalType: 'ServicePrincipal'
  }
}

// --- Blob storage (runbook §1, ADR-009, ADR-039 §4) --------------------------------------------------------------

resource storage 'Microsoft.Storage/storageAccounts@2023-05-01' = {
  name: '${prefix}store'
  location: location
  sku: { name: 'Standard_GRS' }
  kind: 'StorageV2'
  properties: {
    accessTier: 'Hot'
    minimumTlsVersion: 'TLS1_2'
    supportsHttpsTrafficOnly: true
    allowBlobPublicAccess: false
    // The API reaches Blob with the connection string in Key Vault (ADR-009).
    allowSharedKeyAccess: true
  }
}

resource blobs 'Microsoft.Storage/storageAccounts/blobServices@2023-05-01' = {
  parent: storage
  name: 'default'
  properties: {
    isVersioningEnabled: true
    deleteRetentionPolicy: { enabled: true, days: 30 }
    containerDeleteRetentionPolicy: { enabled: true, days: 30 }
    changeFeed: { enabled: true }
    // Point-in-time restore must stay below soft delete (runbook §1).
    restorePolicy: { enabled: true, days: 29 }
  }
}

resource photos 'Microsoft.Storage/storageAccounts/blobServices/containers@2023-05-01' = {
  parent: blobs
  name: 'photos'
  properties: { publicAccess: 'None' }
}

// Outside every restore; append-only for 35 days (ADR-039 §4).
resource ledger 'Microsoft.Storage/storageAccounts/blobServices/containers@2023-05-01' = {
  parent: blobs
  name: 'deletion-ledger'
  properties: { publicAccess: 'None' }
}

resource ledgerImmutability 'Microsoft.Storage/storageAccounts/blobServices/containers/immutabilityPolicies@2023-05-01' = {
  parent: ledger
  name: 'default'
  properties: {
    immutabilityPeriodSinceCreationInDays: 35
    allowProtectedAppendWrites: true
  }
}

// The data-protection ring (DD-P15-06); never restored.
resource ring 'Microsoft.Storage/storageAccounts/blobServices/containers@2023-05-01' = {
  parent: blobs
  name: 'dataprotection'
  properties: { publicAccess: 'None' }
}

resource lifecycle 'Microsoft.Storage/storageAccounts/managementPolicies@2023-05-01' = {
  parent: storage
  name: 'default'
  properties: {
    policy: {
      rules: [
        {
          name: 'deletion-ledger-expiry'
          enabled: true
          type: 'Lifecycle'
          definition: {
            filters: { blobTypes: ['blockBlob'], prefixMatch: ['deletion-ledger/'] }
            actions: {
              baseBlob: { delete: { daysAfterModificationGreaterThan: 35 } }
              version: { delete: { daysAfterCreationGreaterThan: 35 } }
            }
          }
        }
        {
          // ADR-039 §4: a deleted photo must not outlive the 30-day backup window as a previous version.
          name: 'photo-versions-expiry'
          enabled: true
          type: 'Lifecycle'
          definition: {
            filters: { blobTypes: ['blockBlob'], prefixMatch: ['photos/'] }
            actions: {
              version: { delete: { daysAfterCreationGreaterThan: 30 } }
            }
          }
        }
      ]
    }
  }
}

// --- Network: the apps' subnet and the private endpoint to Atlas (ADR-033) ---------------------------------------

resource network 'Microsoft.Network/virtualNetworks@2024-05-01' = {
  name: '${prefix}-network'
  location: location
  properties: {
    addressSpace: { addressPrefixes: [vnetAddressPrefix] }
    subnets: [
      {
        name: 'infrastructure'
        properties: {
          addressPrefix: infrastructureSubnetPrefix
          delegations: [{ name: 'apps', properties: { serviceName: 'Microsoft.App/environments' } }]
        }
      }
      {
        name: 'endpoints'
        properties: { addressPrefix: endpointSubnetPrefix }
      }
    ]
  }
}

resource atlasEndpoint 'Microsoft.Network/privateEndpoints@2024-05-01' = if (!empty(atlasPrivateLinkServiceId)) {
  name: '${prefix}-atlas'
  location: location
  properties: {
    subnet: { id: '${network.id}/subnets/endpoints' }
    manualPrivateLinkServiceConnections: [
      {
        name: 'atlas'
        properties: { privateLinkServiceId: atlasPrivateLinkServiceId }
      }
    ]
  }
}

// --- Container Apps (ADR-057 §2–§4) ------------------------------------------------------------------------------

resource appsEnvironment 'Microsoft.App/managedEnvironments@2025-07-01' = {
  name: '${prefix}-apps'
  location: location
  properties: {
    appLogsConfiguration: {
      destination: 'log-analytics'
      logAnalyticsConfiguration: {
        customerId: logs.properties.customerId
        sharedKey: logs.listKeys().primarySharedKey
      }
    }
    vnetConfiguration: {
      infrastructureSubnetId: '${network.id}/subnets/infrastructure'
      internal: false
    }
    workloadProfiles: [{ name: 'Consumption', workloadProfileType: 'Consumption' }]
  }
}

resource certificate 'Microsoft.App/managedEnvironments/managedCertificates@2025-07-01' = if (deployApps) {
  parent: appsEnvironment
  name: 'public-domain'
  location: location
  properties: {
    subjectName: customDomain
    domainControlValidation: 'CNAME'
  }
}

resource api 'Microsoft.App/containerApps@2025-07-01' = if (deployApps) {
  name: 'api'
  location: location
  tags: { release: release }
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: { '${identity.id}': {} }
  }
  properties: {
    environmentId: appsEnvironment.id
    workloadProfileName: 'Consumption'
    configuration: {
      activeRevisionsMode: 'Single'
      ingress: { external: true, targetPort: 8080, allowInsecure: false, transport: 'http' }
      registries: [{ server: registry.properties.loginServer, identity: identity.id }]
      secrets: [
        { name: 'mongo-connection', keyVaultUrl: '${vault.properties.vaultUri}secrets/mongo-connection', identity: identity.id }
        { name: 'blob-connection', keyVaultUrl: '${vault.properties.vaultUri}secrets/${blobSecret.name}', identity: identity.id }
        { name: 'smtp-password', keyVaultUrl: '${vault.properties.vaultUri}secrets/smtp-password', identity: identity.id }
        { name: 'anthropic-api-key', keyVaultUrl: '${vault.properties.vaultUri}secrets/anthropic-api-key', identity: identity.id }
      ]
    }
    template: {
      containers: [
        {
          name: 'api'
          image: apiImage
          resources: { cpu: json('1.0'), memory: '2Gi' }
          env: [
            { name: 'ASPNETCORE_ENVIRONMENT', value: 'Production' }
            { name: 'Mongo__ConnectionString', secretRef: 'mongo-connection' }
            { name: 'Blob__ConnectionString', secretRef: 'blob-connection' }
            { name: 'Email__Smtp__Host', value: 'smtp.azurecomm.net' }
            { name: 'Email__Smtp__Port', value: '587' }
            { name: 'Email__Smtp__EnableSsl', value: 'true' }
            { name: 'Email__Smtp__Sender', value: 'noreply@${senderDomain}' }
            { name: 'Email__Smtp__Username', value: smtpUsername }
            { name: 'Email__Smtp__Password', secretRef: 'smtp-password' }
            { name: 'Anthropic__ApiKey', secretRef: 'anthropic-api-key' }
            { name: 'Accounts__PublicBaseUrl', value: 'https://${customDomain}' }
            { name: 'Accounts__DataProtection__BlobContainer', value: ring.name }
            { name: 'Accounts__DataProtection__KeyVaultKeyId', value: ringKey.properties.keyUri }
            { name: 'Accounts__DataProtection__ManagedIdentityClientId', value: identity.properties.clientId }
            { name: 'ReverseProxy__TrustedNetworks__0', value: infrastructureSubnetPrefix }
          ]
          probes: [
            { type: 'Liveness', httpGet: { path: '/api/v1/health/live', port: 8080 }, periodSeconds: 10 }
            { type: 'Readiness', httpGet: { path: '/api/v1/health/ready', port: 8080 }, periodSeconds: 5 }
          ]
        }
      ]
      // N = 4 behind the per-replica limits (DD-P15-12).
      scale: {
        minReplicas: 2
        maxReplicas: 4
        rules: [{ name: 'http', http: { metadata: { concurrentRequests: '100' } } }]
      }
    }
  }
  dependsOn: [cryptoUser, secretsUser, acrPull]
}

resource web 'Microsoft.App/containerApps@2025-07-01' = if (deployApps) {
  name: 'web'
  location: location
  tags: { release: release }
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: { '${identity.id}': {} }
  }
  properties: {
    environmentId: appsEnvironment.id
    workloadProfileName: 'Consumption'
    configuration: {
      activeRevisionsMode: 'Single'
      ingress: { external: true, targetPort: 8080, allowInsecure: false, transport: 'http' }
      registries: [{ server: registry.properties.loginServer, identity: identity.id }]
    }
    template: {
      containers: [
        {
          name: 'web'
          image: webImage
          resources: { cpu: json('0.25'), memory: '0.5Gi' }
          probes: [
            { type: 'Liveness', httpGet: { path: '/', port: 8080 }, periodSeconds: 10 }
            { type: 'Readiness', httpGet: { path: '/', port: 8080 }, periodSeconds: 5 }
          ]
        }
      ]
      scale: {
        minReplicas: 2
        maxReplicas: 4
        rules: [{ name: 'http', http: { metadata: { concurrentRequests: '200' } } }]
      }
    }
  }
  // The API switches first (DD-P15-09).
  dependsOn: [api, acrPull]
}

// One domain: the API's prefixes to `api`, everything else to `web` (ADR-033, runbook §5a). The catch-all is last.
resource routes 'Microsoft.App/managedEnvironments/httpRouteConfigs@2025-07-01' = if (deployApps) {
  parent: appsEnvironment
  name: 'public'
  properties: {
    customDomains: [{ name: customDomain, bindingType: 'SniEnabled', certificateId: certificate.id }]
    rules: [
      {
        description: 'API, OAuth and MCP'
        routes: [
          { match: { prefix: '/api/' } }
          { match: { prefix: '/mcp' } }
          { match: { prefix: '/oauth/authorize' } }
          { match: { prefix: '/oauth/token' } }
          { match: { prefix: '/oauth/register' } }
          { match: { prefix: '/oauth/revoke' } }
          { match: { prefix: '/.well-known/' } }
        ]
        targets: [{ containerApp: 'api' }]
      }
      {
        description: 'The single-page app'
        routes: [{ match: { prefix: '/' } }]
        targets: [{ containerApp: 'web' }]
      }
    ]
  }
  dependsOn: [api, web]
}

// --- E-mail (ADR-034: data location Europe) ----------------------------------------------------------------------

resource emailService 'Microsoft.Communication/emailServices@2023-04-01' = {
  name: '${prefix}-email'
  location: 'global'
  properties: { dataLocation: 'Europe' }
}

resource emailDomain 'Microsoft.Communication/emailServices/domains@2023-04-01' = {
  parent: emailService
  name: senderDomain
  location: 'global'
  properties: {
    domainManagement: 'CustomerManaged'
    userEngagementTracking: 'Disabled'
  }
}

resource communication 'Microsoft.Communication/communicationServices@2023-04-01' = {
  name: '${prefix}-communication'
  location: 'global'
  properties: {
    dataLocation: 'Europe'
    // A customer-managed domain can be linked only once verified (SPF, DKIM, DMARC; checklist R-34), so the bootstrap
    // stage creates it unlinked and the first release links it (DD-P15-42).
    linkedDomains: deployApps ? [emailDomain.id] : []
  }
}

// --- Alerts (runbook §4, T-SP-02, NFR-11; thresholds DD-P15-11) --------------------------------------------------

resource owner 'Microsoft.Insights/actionGroups@2023-01-01' = {
  name: '${prefix}-owner'
  location: 'global'
  properties: {
    groupShortName: 'resumiser'
    enabled: true
    emailReceivers: [{ name: 'owner', emailAddress: alertEmail, useCommonAlertSchema: true }]
  }
}

resource purgePending 'Microsoft.Insights/scheduledQueryRules@2023-12-01' = {
  name: '${prefix}-purge-pending'
  location: location
  properties: {
    displayName: 'Account erasure is behind (FR-ACC-03 24 h at risk)'
    severity: 2
    enabled: true
    scopes: [logs.id]
    evaluationFrequency: 'PT15M'
    windowSize: 'PT1H'
    criteria: {
      allOf: [{ query: '${appLogs} and Log_s has "account_purge_pending"', timeAggregation: 'Count', operator: 'GreaterThanOrEqual', threshold: 4, failingPeriods: { numberOfEvaluationPeriods: 1, minFailingPeriodsToAlert: 1 } }]
    }
    actions: { actionGroups: [owner.id] }
  }
}

resource lifecyclePending 'Microsoft.Insights/scheduledQueryRules@2023-12-01' = {
  name: '${prefix}-lifecycle-pending'
  location: location
  properties: {
    displayName: 'Resume purges or photo removals are not finishing'
    severity: 3
    enabled: true
    scopes: [logs.id]
    evaluationFrequency: 'PT15M'
    windowSize: 'PT1H'
    criteria: {
      allOf: [{ query: '${appLogs} and Log_s has "resume_lifecycle_pending"', timeAggregation: 'Count', operator: 'GreaterThanOrEqual', threshold: 4, failingPeriods: { numberOfEvaluationPeriods: 1, minFailingPeriodsToAlert: 1 } }]
    }
    actions: { actionGroups: [owner.id] }
  }
}

resource trashPending 'Microsoft.Insights/scheduledQueryRules@2023-12-01' = {
  name: '${prefix}-trash-pending'
  location: location
  properties: {
    displayName: 'Expired resumes are hidden but not deleted'
    severity: 3
    enabled: true
    scopes: [logs.id]
    evaluationFrequency: 'PT30M'
    windowSize: 'PT2H'
    criteria: {
      allOf: [{ query: '${appLogs} and Log_s has "trash_expiry_pending"', timeAggregation: 'Count', operator: 'GreaterThanOrEqual', threshold: 2, failingPeriods: { numberOfEvaluationPeriods: 1, minFailingPeriodsToAlert: 1 } }]
    }
    actions: { actionGroups: [owner.id] }
  }
}

resource mailDeferred 'Microsoft.Insights/scheduledQueryRules@2023-12-01' = {
  name: '${prefix}-mail-deferred'
  location: location
  properties: {
    displayName: 'Verification or reset mail left the fast-retry window'
    severity: 2
    enabled: true
    scopes: [logs.id]
    evaluationFrequency: 'PT15M'
    windowSize: 'PT1H'
    criteria: {
      allOf: [{ query: '${appLogs} and Log_s has "account_mail_delivery_failed" | parse Log_s with * "deferred, " LongDeferrals:long " left" * | where LongDeferrals > 0', timeAggregation: 'Count', operator: 'GreaterThanOrEqual', threshold: 1, failingPeriods: { numberOfEvaluationPeriods: 1, minFailingPeriodsToAlert: 1 } }]
    }
    actions: { actionGroups: [owner.id] }
  }
}

resource jobFailed 'Microsoft.Insights/scheduledQueryRules@2023-12-01' = {
  name: '${prefix}-job-failed'
  location: location
  properties: {
    displayName: 'A scheduled job threw'
    severity: 2
    enabled: true
    scopes: [logs.id]
    evaluationFrequency: 'PT5M'
    windowSize: 'PT15M'
    criteria: {
      allOf: [{ query: '${appLogs} and Log_s has "scheduled_job_failed"', timeAggregation: 'Count', operator: 'GreaterThanOrEqual', threshold: 1, failingPeriods: { numberOfEvaluationPeriods: 1, minFailingPeriodsToAlert: 1 } }]
    }
    actions: { actionGroups: [owner.id] }
  }
}

resource requestFailed 'Microsoft.Insights/scheduledQueryRules@2023-12-01' = {
  name: '${prefix}-request-failed'
  location: location
  properties: {
    displayName: 'Unhandled request failures'
    severity: 1
    enabled: true
    scopes: [logs.id]
    evaluationFrequency: 'PT5M'
    windowSize: 'PT5M'
    criteria: {
      allOf: [{ query: '${appLogs} and Log_s has "request_failed"', timeAggregation: 'Count', operator: 'GreaterThanOrEqual', threshold: 5, failingPeriods: { numberOfEvaluationPeriods: 1, minFailingPeriodsToAlert: 1 } }]
    }
    actions: { actionGroups: [owner.id] }
  }
}

// T-SP-02: ten times the per-account back-off across all accounts, so one user's typos never page.
resource loginFailures 'Microsoft.Insights/scheduledQueryRules@2023-12-01' = {
  name: '${prefix}-login-failures'
  location: location
  properties: {
    displayName: 'Login failure spike (credential stuffing)'
    severity: 1
    enabled: true
    scopes: [logs.id]
    evaluationFrequency: 'PT5M'
    windowSize: 'PT5M'
    criteria: {
      allOf: [{ query: '${appLogs} and Log_s contains "security_audit login failure"', timeAggregation: 'Count', operator: 'GreaterThanOrEqual', threshold: 50, failingPeriods: { numberOfEvaluationPeriods: 1, minFailingPeriodsToAlert: 1 } }]
    }
    actions: { actionGroups: [owner.id] }
  }
}

// NFR-13: browser-reported PDF failures.
resource pdfFailures 'Microsoft.Insights/scheduledQueryRules@2023-12-01' = {
  name: '${prefix}-pdf-failures'
  location: location
  properties: {
    displayName: 'PDF export failures reported by browsers'
    severity: 3
    enabled: true
    scopes: [logs.id]
    evaluationFrequency: 'PT15M'
    windowSize: 'PT1H'
    criteria: {
      allOf: [{ query: '${appLogs} and Log_s has "client_event" and Log_s has "export_failed"', timeAggregation: 'Count', operator: 'GreaterThanOrEqual', threshold: 20, failingPeriods: { numberOfEvaluationPeriods: 1, minFailingPeriodsToAlert: 1 } }]
    }
    actions: { actionGroups: [owner.id] }
  }
}

// NFR-11: readiness from three EU test locations every five minutes.
resource readiness 'Microsoft.Insights/webtests@2022-06-15' = {
  name: '${prefix}-readiness'
  location: location
  tags: { 'hidden-link:${insights.id}': 'Resource' }
  kind: 'standard'
  properties: {
    SyntheticMonitorId: '${prefix}-readiness'
    Name: 'Readiness'
    Enabled: true
    Frequency: 300
    Timeout: 30
    Kind: 'standard'
    RetryEnabled: true
    Locations: [{ Id: 'emea-nl-ams-azr' }, { Id: 'emea-fr-pra-edge' }, { Id: 'emea-se-sto-edge' }]
    Request: { RequestUrl: 'https://${customDomain}/api/v1/health/ready', HttpVerb: 'GET' }
    ValidationRules: { ExpectedHttpStatusCode: 200, SSLCheck: true, SSLCertRemainingLifetimeCheck: 14 }
  }
}

resource availability 'Microsoft.Insights/metricAlerts@2018-03-01' = {
  name: '${prefix}-availability'
  location: 'global'
  properties: {
    description: 'Readiness fails from two of three EU locations (NFR-11)'
    severity: 1
    enabled: true
    scopes: [readiness.id, insights.id]
    evaluationFrequency: 'PT1M'
    windowSize: 'PT5M'
    criteria: {
      'odata.type': 'Microsoft.Azure.Monitor.WebtestLocationAvailabilityCriteria'
      webTestId: readiness.id
      componentId: insights.id
      failedLocationCount: 2
    }
    actions: [{ actionGroupId: owner.id }]
  }
}
