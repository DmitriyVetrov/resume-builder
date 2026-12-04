"""P15 AC-P15-04 (DD-P15-04, 07, 11, 12): the Azure Bicep carries every setting the runbook marked P15.

Each check is a function over the compiled ARM template that returns the problems it finds. A test runs it on the
real template (no problem) and on a mutated copy (at least one problem), so a check that cannot fail is caught.
"""
import copy
import json
import re
import unittest

from infra_helpers import ROOT, run

MAIN = 'infrastructure/azure/main.bicep'
EXAMPLE = 'infrastructure/azure/main.parameters.example.json'
BICEP = 'scripts/release/bicep.sh'
LOCATION = "[parameters('location')]"
GLOBAL_TYPES = ('Microsoft.Communication/', 'Microsoft.Insights/actionGroups', 'Microsoft.Insights/metricAlerts', 'Microsoft.Network/privateDnsZones')  # global, metadata only
EU_TEST_LOCATIONS = {'emea-nl-ams-azr', 'emea-fr-pra-edge', 'emea-se-sto-edge'}
API_PREFIXES = {'/api/', '/mcp', '/oauth/authorize', '/oauth/token', '/oauth/register', '/oauth/revoke', '/.well-known/'}
ALERTS = {  # DD-P15-11: name fragment -> (event in the query, threshold, window)
    'purge-pending': ('account_purge_pending', 4, 'PT1H'),
    'lifecycle-pending': ('resume_lifecycle_pending', 4, 'PT1H'),
    'trash-pending': ('trash_expiry_pending', 2, 'PT2H'),
    'mail-deferred': ('account_mail_delivery_failed', 1, 'PT1H'),
    'job-failed': ('scheduled_job_failed', 1, 'PT15M'),
    'request-failed': ('request_failed', 5, 'PT5M'),
    'login-failures': ('security_audit login failure', 50, 'PT5M'),
    'pdf-failures': ('client_event', 20, 'PT1H'),
}
_compiled = {}


def compiled():
    if 'template' not in _compiled:
        if not (ROOT / MAIN).exists():
            raise AssertionError(f'ARTIFACT_MISSING {MAIN}')
        if not (ROOT / BICEP).exists():
            raise AssertionError(f'ARTIFACT_MISSING {BICEP}')
        result = run('bash', BICEP, 'build', MAIN, '--stdout', timeout=300)
        assert result.returncode == 0, result.stderr
        _compiled['template'] = json.loads(result.stdout)
        _compiled['stderr'] = result.stderr
    return copy.deepcopy(_compiled['template'])


def resources(template, kind):
    items = template['resources']
    items = items.values() if isinstance(items, dict) else items
    return [r for r in items if r['type'].lower() == kind.lower()]


def one(template, kind, fragment=''):
    found = [r for r in resources(template, kind) if fragment in r['name']]
    assert len(found) == 1, f'{kind} {fragment!r}: {len(found)} found'
    return found[0]


def app(template, name):
    return one(template, 'Microsoft.App/containerApps', name)


def env_of(container_app):
    container = container_app['properties']['template']['containers'][0]
    return {e['name']: e for e in container.get('env', [])}


def guard(fn):
    """A check that raises (a resource missing) reports that as a problem."""
    def wrapped(template):
        try:
            return fn(template)
        except (AssertionError, KeyError, IndexError, TypeError) as exc:
            return [f'{fn.__name__}: {exc!r}']
    wrapped.__name__ = fn.__name__
    return wrapped


@guard
def check_location(t):
    problems = []
    param = t['parameters'].get('location', {})
    if param.get('allowedValues') != ['germanywestcentral']:
        problems.append(f"location allowedValues {param.get('allowedValues')}")
    items = t['resources'].values() if isinstance(t['resources'], dict) else t['resources']
    for r in items:
        if 'location' not in r:
            continue
        if r['type'].startswith(GLOBAL_TYPES):
            if r['location'] != 'global':
                problems.append(f"{r['type']} at {r['location']}")
        elif r['location'] != LOCATION:
            problems.append(f"{r['type']} {r['name']} at {r['location']}")
    return problems


@guard
def check_storage(t):
    problems = []
    account = one(t, 'Microsoft.Storage/storageAccounts')
    props = account['properties']
    if account['sku']['name'] != 'Standard_GRS':
        problems.append('replication is not GRS')
    for key, value in (('allowBlobPublicAccess', False), ('supportsHttpsTrafficOnly', True), ('minimumTlsVersion', 'TLS1_2'), ('allowSharedKeyAccess', True)):
        if props.get(key) != value:
            problems.append(f'{key}={props.get(key)}')
    blob = one(t, 'Microsoft.Storage/storageAccounts/blobServices')['properties']
    if blob.get('isVersioningEnabled') is not True:
        problems.append('versioning off')
    if blob.get('deleteRetentionPolicy') != {'enabled': True, 'days': 30}:
        problems.append(f"soft delete {blob.get('deleteRetentionPolicy')}")
    if blob.get('containerDeleteRetentionPolicy') != {'enabled': True, 'days': 30}:
        problems.append(f"container soft delete {blob.get('containerDeleteRetentionPolicy')}")
    if blob.get('changeFeed', {}).get('enabled') is not True:
        problems.append('change feed off (point-in-time restore needs it)')
    if blob.get('restorePolicy') != {'enabled': True, 'days': 29}:
        problems.append(f"restore policy {blob.get('restorePolicy')}")
    names = {re.sub(r"^.*'([a-z-]+)'\)?]$", r'\1', c['name']) for c in resources(t, 'Microsoft.Storage/storageAccounts/blobServices/containers')}
    for needed in ('photos', 'deletion-ledger', 'dataprotection'):
        if not any(needed in n for n in names):
            problems.append(f'container {needed} missing')
    for c in resources(t, 'Microsoft.Storage/storageAccounts/blobServices/containers'):
        if c['properties'].get('publicAccess') != 'None':
            problems.append(f"{c['name']} public access {c['properties'].get('publicAccess')}")
    return problems


@guard
def check_ledger_retention(t):
    problems = []
    policy = one(t, 'Microsoft.Storage/storageAccounts/blobServices/containers/immutabilityPolicies')
    if 'deletion-ledger' not in policy['name']:
        problems.append(f"immutability on {policy['name']}")
    props = policy['properties']
    if props.get('immutabilityPeriodSinceCreationInDays') != 35 or props.get('allowProtectedAppendWrites') is not True:
        problems.append(f'ledger immutability {props}')
    rules = {r['name']: r for r in one(t, 'Microsoft.Storage/storageAccounts/managementPolicies')['properties']['policy']['rules']}
    ledger = rules.get('deletion-ledger-expiry', {}).get('definition', {})
    if ledger.get('filters', {}).get('prefixMatch') != ['deletion-ledger/']:
        problems.append('ledger lifecycle filter')
    if ledger.get('actions', {}).get('baseBlob', {}).get('delete', {}).get('daysAfterModificationGreaterThan') != 35:
        problems.append('ledger lifecycle is not 35 days')
    photos = rules.get('photo-versions-expiry', {}).get('definition', {})
    if photos.get('filters', {}).get('prefixMatch') != ['photos/']:
        problems.append('photo version lifecycle filter')
    if photos.get('actions', {}).get('version', {}).get('delete', {}).get('daysAfterCreationGreaterThan') != 30:
        problems.append('previous photo versions are not deleted after 30 days (ADR-039 §4)')
    return problems


@guard
def check_logs(t):
    problems = []
    workspace = one(t, 'Microsoft.OperationalInsights/workspaces')
    if workspace['properties'].get('retentionInDays') != 30:
        problems.append(f"workspace retention {workspace['properties'].get('retentionInDays')}")
    env = one(t, 'Microsoft.App/managedEnvironments')['properties']
    if env.get('appLogsConfiguration', {}).get('destination') != 'log-analytics':
        problems.append('environment logs do not go to the workspace')
    return problems


@guard
def check_registry_and_vault(t):
    problems = []
    acr = one(t, 'Microsoft.ContainerRegistry/registries')
    if acr['properties'].get('adminUserEnabled') is not False:
        problems.append('ACR admin user enabled')
    vault = one(t, 'Microsoft.KeyVault/vaults')['properties']
    for key, value in (('enableRbacAuthorization', True), ('enablePurgeProtection', True), ('enableSoftDelete', True)):
        if vault.get(key) != value:
            problems.append(f'Key Vault {key}={vault.get(key)}')
    key = one(t, 'Microsoft.KeyVault/vaults/keys')['properties']
    if key.get('kty') != 'RSA' or set(key.get('keyOps', [])) != {'wrapKey', 'unwrapKey'}:
        problems.append(f'ring key {key}')
    roles = ' '.join(json.dumps(r['properties']) for r in resources(t, 'Microsoft.Authorization/roleAssignments'))
    for role, label in (('12338af0-0e69-4776-bea7-57ae8d297424', 'Key Vault Crypto User'), ('4633458b-17de-408a-b874-0445c86b69e6', 'Key Vault Secrets User'), ('7f951dda-4ed3-4680-a7ca-43fe172d538d', 'AcrPull')):
        if role not in roles:
            problems.append(f'role {label} not assigned')
    return problems


@guard
def check_apps(t):
    problems = []
    for name, probes in (('api', {'Liveness': '/api/v1/health/live', 'Readiness': '/api/v1/health/ready'}), ('web', {'Liveness': '/', 'Readiness': '/'})):
        a = app(t, name)
        config = a['properties']['configuration']
        ingress = config.get('ingress', {})
        if ingress.get('allowInsecure') is not False or ingress.get('targetPort') != 8080:
            problems.append(f'{name} ingress {ingress}')
        if config.get('activeRevisionsMode') != 'Single':
            problems.append(f'{name} revision mode {config.get("activeRevisionsMode")}')
        if not all('identity' in r for r in config.get('registries', [])) or not config.get('registries'):
            problems.append(f'{name} pulls without a managed identity')
        scale = a['properties']['template']['scale']
        if (scale.get('minReplicas'), scale.get('maxReplicas')) != (2, 4):
            problems.append(f'{name} replicas {scale.get("minReplicas")}-{scale.get("maxReplicas")}')
        container = a['properties']['template']['containers'][0]
        seen = {p['type']: p['httpGet']['path'] for p in container.get('probes', [])}
        if seen != probes:
            problems.append(f'{name} probes {seen}')
        if a.get('condition') != "[parameters('deployApps')]":
            problems.append(f'{name} is not skipped by deployApps=false (DD-P15-41)')
        if a.get('tags', {}).get('release') != "[parameters('release')]":
            problems.append(f'{name} does not carry the release tag (DD-P15-34)')
        image = container['image']
        if image != f"[parameters('{name}Image')]":
            problems.append(f'{name} image {image}')
    return problems


@guard
def check_api_settings(t):
    problems = []
    api = app(t, 'api')
    env = env_of(api)
    expected_values = {
        'ASPNETCORE_ENVIRONMENT': 'Production',
        'Accounts__DataProtection__BlobContainer': 'dataprotection',
    }
    for name, value in expected_values.items():
        if env.get(name, {}).get('value') != value:
            problems.append(f'{name}={env.get(name)}')
    for name in ('ReverseProxy__TrustedNetworks__0', 'Accounts__PublicBaseUrl', 'Accounts__DataProtection__KeyVaultKeyId', 'Accounts__DataProtection__ManagedIdentityClientId'):
        if not env.get(name, {}).get('value'):
            problems.append(f'{name} missing')
    subnets = one(t, 'Microsoft.Network/virtualNetworks')['properties']['subnets']
    infra = [s for s in subnets if s['name'] == 'infrastructure']
    if not infra or env.get('ReverseProxy__TrustedNetworks__0', {}).get('value') != infra[0]['properties']['addressPrefix']:
        problems.append('trusted network is not the infrastructure subnet')
    if "parameters('customDomain')" not in env.get('Accounts__PublicBaseUrl', {}).get('value', '') or not env['Accounts__PublicBaseUrl']['value'].startswith("[format('https://"):
        problems.append('public base URL is not https on the custom domain')
    for name in ('Mongo__ConnectionString', 'Blob__ConnectionString', 'Email__Smtp__Password'):
        if 'secretRef' not in env.get(name, {}):
            problems.append(f'{name} is not a secret reference')
    for secret in api['properties']['configuration'].get('secrets', []):
        if 'value' in secret or 'keyVaultUrl' not in secret or 'identity' not in secret:
            problems.append(f"secret {secret.get('name')} is not a Key Vault reference")
    return problems


@guard
def check_routes(t):
    problems = []
    route = one(t, 'Microsoft.App/managedEnvironments/httpRouteConfigs')['properties']
    domains = route.get('customDomains', [])
    if len(domains) != 1 or domains[0].get('bindingType') != 'SniEnabled':
        problems.append(f'custom domain {domains}')
    rules = route.get('rules', [])
    to_api = {m['match']['prefix'] for r in rules if r['targets'][0]['containerApp'] == 'api' for m in r['routes']}
    to_web = {m['match']['prefix'] for r in rules if r['targets'][0]['containerApp'] == 'web' for m in r['routes']}
    if to_api != API_PREFIXES:
        problems.append(f'api prefixes {sorted(to_api)}')
    if to_web != {'/'}:
        problems.append(f'web prefixes {sorted(to_web)}')
    if rules and rules[-1]['targets'][0]['containerApp'] != 'web':
        problems.append('the catch-all web rule is not last')
    return problems


@guard
def check_email(t):
    problems = []
    for kind in ('Microsoft.Communication/emailServices', 'Microsoft.Communication/communicationServices'):
        if one(t, kind)['properties'].get('dataLocation') != 'Europe':
            problems.append(f'{kind} data location')
    # Delta 7: a customer-managed domain is linked only after it is verified, i.e. in the apps stage, not the bootstrap.
    linked = json.dumps(one(t, 'Microsoft.Communication/communicationServices')['properties'].get('linkedDomains'))
    if "parameters('deployApps')" not in linked:
        problems.append('the e-mail domain is linked in the bootstrap stage, before it can be verified')
    return problems


@guard
def check_alerts(t):
    problems = []
    rules = resources(t, 'Microsoft.Insights/scheduledQueryRules')
    for fragment, (event, threshold, window) in ALERTS.items():
        found = [r for r in rules if fragment in r['name']]
        if len(found) != 1:
            problems.append(f'alert {fragment}: {len(found)}')
            continue
        props = found[0]['properties']
        criterion = props['criteria']['allOf'][0]
        if event not in criterion['query'] or criterion.get('threshold') != threshold or props.get('windowSize') != window:
            problems.append(f"alert {fragment}: {criterion.get('threshold')} in {props.get('windowSize')}")
        if criterion.get('operator') != 'GreaterThanOrEqual':
            problems.append(f'alert {fragment} operator')
        if not props.get('actions', {}).get('actionGroups'):
            problems.append(f'alert {fragment} notifies nobody')
    test = one(t, 'Microsoft.Insights/webtests')['properties']
    url = test['Request']['RequestUrl']
    if "format('https://{0}/api/v1/health/ready'" not in url or "parameters('customDomain')" not in url or test.get('Frequency') != 300:
        problems.append(f"availability test {test['Request']['RequestUrl']} every {test.get('Frequency')}")
    locations = {l['Id'] for l in test.get('Locations', [])}
    if len(locations) < 3 or not locations <= EU_TEST_LOCATIONS:
        problems.append(f'availability test locations {sorted(locations)}')
    alert = one(t, 'Microsoft.Insights/metricAlerts')['properties']
    if alert['criteria'].get('failedLocationCount') != 2:
        problems.append(f"availability alert {alert['criteria']}")
    group = one(t, 'Microsoft.Insights/actionGroups')['properties']
    if group.get('emailReceivers', [{}])[0].get('emailAddress') != "[parameters('alertEmail')]":
        problems.append('action group does not mail the alert address')
    return problems


@guard
def check_atlas_endpoint(t):
    problems = []
    endpoint = one(t, 'Microsoft.Network/privateEndpoints')
    connection = endpoint['properties'].get('manualPrivateLinkServiceConnections', [{}])[0]
    if connection.get('properties', {}).get('privateLinkServiceId') != "[parameters('atlasPrivateLinkServiceId')]":
        problems.append('Atlas private endpoint does not use the Atlas endpoint service')
    # Delta 7: the bootstrap stage runs before Atlas exists, so the endpoint waits for its service ID.
    if "parameters('atlasPrivateLinkServiceId')" not in endpoint.get('condition', ''):
        problems.append('the Atlas endpoint is required before Atlas exists')
    if 'defaultValue' not in t['parameters'].get('atlasPrivateLinkServiceId', {}):
        problems.append('atlasPrivateLinkServiceId is required in the bootstrap stage')
    return problems


SECRET_PATTERN = re.compile(r'(AccountKey=[A-Za-z0-9+/]{20}|mongodb(\+srv)?://[^"\s]*:[^"\s@]+@|sk-ant-[A-Za-z0-9_-]{10}|-----BEGIN)')


def check_no_secret_values(text):
    return [m.group(0)[:20] for m in SECRET_PATTERN.finditer(text)]


CHECKS = [check_location, check_storage, check_ledger_retention, check_logs, check_registry_and_vault, check_apps,
          check_api_settings, check_routes, check_email, check_alerts, check_atlas_endpoint]


def set_path(t, kind, fragment, path, value):
    target = one(t, kind, fragment)
    for key in path[:-1]:
        target = target[key]
    if value is DELETE:
        del target[path[-1]]
    else:
        target[path[-1]] = value
    return t


DELETE = object()
MUTATIONS = {
    check_location: lambda t: set_path(t, 'Microsoft.KeyVault/vaults', '', ('location',), 'westeurope'),
    check_storage: lambda t: set_path(t, 'Microsoft.Storage/storageAccounts/blobServices', '', ('properties', 'restorePolicy', 'days'), 35),
    check_ledger_retention: lambda t: set_path(t, 'Microsoft.Storage/storageAccounts/blobServices/containers/immutabilityPolicies', '', ('properties', 'allowProtectedAppendWrites'), False),
    check_logs: lambda t: set_path(t, 'Microsoft.OperationalInsights/workspaces', '', ('properties', 'retentionInDays'), 90),
    check_registry_and_vault: lambda t: set_path(t, 'Microsoft.KeyVault/vaults', '', ('properties', 'enablePurgeProtection'), DELETE),
    check_apps: lambda t: set_path(t, 'Microsoft.App/containerApps', 'api', ('properties', 'configuration', 'ingress', 'allowInsecure'), True),
    check_api_settings: lambda t: _drop_env(t, 'ReverseProxy__TrustedNetworks__0'),
    check_routes: lambda t: _drop_route(t, '/mcp'),
    check_email: lambda t: set_path(t, 'Microsoft.Communication/emailServices', '', ('properties', 'dataLocation'), 'United States'),
    check_alerts: lambda t: _retune_alert(t, 'login-failures', 500),
    check_atlas_endpoint: lambda t: set_path(t, 'Microsoft.Network/privateEndpoints', '', ('properties', 'manualPrivateLinkServiceConnections'), []),
}


def _drop_env(t, name):
    container = app(t, 'api')['properties']['template']['containers'][0]
    container['env'] = [e for e in container['env'] if e['name'] != name]
    return t


def _drop_route(t, prefix):
    for rule in one(t, 'Microsoft.App/managedEnvironments/httpRouteConfigs')['properties']['rules']:
        rule['routes'] = [r for r in rule['routes'] if r['match']['prefix'] != prefix]
    return t


def _retune_alert(t, fragment, threshold):
    rule = [r for r in resources(t, 'Microsoft.Insights/scheduledQueryRules') if fragment in r['name']][0]
    rule['properties']['criteria']['allOf'][0]['threshold'] = threshold
    return t


class AzureInfrastructureTests(unittest.TestCase):
    def test_iac00_compiles_without_warnings_and_lints_clean(self):
        compiled()
        self.assertNotIn('Warning', _compiled['stderr'], _compiled['stderr'])
        lint = run('bash', BICEP, 'lint', MAIN, timeout=300)
        self.assertEqual((lint.returncode, lint.stdout.strip(), lint.stderr.strip()), (0, '', ''))

    def test_iac01_to_iac11_the_runbook_settings_hold(self):
        template = compiled()
        for check in CHECKS:
            with self.subTest(check=check.__name__):
                self.assertEqual([], check(template))

    def test_iac12_each_check_fails_on_a_template_without_its_setting(self):
        for check in CHECKS:
            with self.subTest(check=check.__name__):
                mutated = MUTATIONS[check](compiled())
                self.assertNotEqual([], check(mutated), f'{check.__name__} passed a mutated template')

    def test_iac13_no_secret_value_in_the_template_or_the_example_parameters(self):
        if not (ROOT / EXAMPLE).exists():
            raise AssertionError(f'ARTIFACT_MISSING {EXAMPLE}')
        for path in (MAIN, EXAMPLE):
            with self.subTest(path=path):
                self.assertEqual([], check_no_secret_values((ROOT / path).read_text()))
        self.assertEqual([], check_no_secret_values(json.dumps(compiled())))
        self.assertNotEqual([], check_no_secret_values('"Server=mongodb+srv://admin:hunter2@cluster0.example.net"'))
        example = json.loads((ROOT / EXAMPLE).read_text())['parameters']
        self.assertEqual(set(example), set(compiled()['parameters']) - {k for k, v in compiled()['parameters'].items() if 'defaultValue' in v})

    def test_iac14_the_bicep_compiler_is_pinned_by_version_and_checksum(self):
        script = (ROOT / BICEP).read_text() if (ROOT / BICEP).exists() else ''
        self.assertRegex(script, r'BICEP_VERSION=0\.49\.2\b')
        self.assertRegex(script, r'BICEP_SHA256=[0-9a-f]{64}\b')
        self.assertIn('sha256sum', script)
        self.assertEqual(run('git', 'check-ignore', '-q', '.cache/bicep/bicep').returncode, 0)


if __name__ == '__main__':
    unittest.main()
