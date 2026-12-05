"""INF-01 (ADR-058): the Terraform demo stand matches the owner's demo profile and production's settings.

Nothing here reaches Azure, Entra, Atlas or GitHub (DD-INF-17). The Terraform tests run with mocked providers; the
policy checks read the state of a mocked apply, as test_azure_iac.py reads the compiled ARM template. Each check is a
function that returns the problems it finds, and each is shown to fail on a state mutated for its rule. The scripts
run with stub binaries on PATH.
"""
import copy
import http.server
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
import threading
import time
import unittest

from infra_helpers import ROOT, image_for, read, run

TF = 'infrastructure/terraform'
TF_DIR = ROOT / TF
MAIN_BICEP = 'infrastructure/azure/main.bicep'
SPLIT = TF_DIR / '.tftest-split'  # Terraform accepts a test directory only inside the module
PLUGINS = ROOT / '.cache/terraform/plugins'
SCRIPTS = ('up.sh', 'test.sh', 'down.sh', 'lib.sh', 'bootstrap.sh', 'ci.sh')
WORKFLOW = '.github/workflows/demo.yml'
REPO = 'octo-owner/resume-builder'
TENANT = '11111111-1111-4111-8111-111111111111'
CLIENT = '66666666-6666-4666-8666-666666666666'
WORKFLOW_SP = '88888888-8888-4888-8888-888888888888'
ME = '77777777-7777-4777-8777-777777777777'
EXTRA_OWNER = '99999999-9999-4999-8999-999999999999'
OWNER = 'octo-owner'
DEFAULT_DOMAIN = 'calmriver-1a2b3c4d.germanywestcentral.azurecontainerapps.io'
VAULT_URI = 'https://demo-vault.vault.azure.net/'
IDENTITY_ID = '/subscriptions/00000000-0000-4000-8000-000000000000/resourceGroups/demo-demo/providers/Microsoft.ManagedIdentity/userAssignedIdentities/demo-apps'
IDENTITY_CLIENT = '44444444-4444-4444-8444-444444444444'
IDENTITY_PRINCIPAL = '55555555-5555-4555-8555-555555555555'
OPERATOR = '22222222-2222-4222-8222-222222222222'
SECRETS = {'mongo-connection', 'blob-connection', 'smtp-password', 'anthropic-api-key'}
CONTAINERS = {'photos', 'deletion-ledger', 'dataprotection'}
ACS_TYPES = ('azurerm_email_communication_service', 'azurerm_email_communication_service_domain', 'azurerm_communication_service',
             'azurerm_communication_service_email_domain_association', 'azuread_application', 'azuread_service_principal',
             'azuread_application_password')
FORBIDDEN_TYPES = ('azurerm_container_registry', 'azurerm_kubernetes_cluster', 'azurerm_application_insights', 'azurerm_monitor_action_group',
                   'azurerm_monitor_scheduled_query_rules_alert', 'azurerm_monitor_scheduled_query_rules_alert_v2', 'azurerm_monitor_metric_alert',
                   'azurerm_application_insights_standard_web_test', 'azurerm_application_insights_web_test', 'azurerm_private_endpoint',
                   'azurerm_storage_container_immutability_policy', 'azurerm_storage_management_policy', 'mongodbatlas_cloud_backup_schedule')
COMPUTED_LOCATION = ('azurerm_container_app',)
# INF-03: the Job Hunt subscription (Azure for Students) may deploy only to five regions; the demo default is the EU one
# of them nearest Germany. Germany West Central stays allowed for a subscription without that policy.
DEMO_LOCATION = 'swedencentral'
ALLOWED_LOCATIONS = {'swedencentral', 'germanywestcentral'}
_cache = {}


# --- Terraform ---------------------------------------------------------------------------------------------------------

def tf_env():
    env = dict(os.environ, TF_PLUGIN_CACHE_DIR=str(PLUGINS), TF_IN_AUTOMATION='1', CHECKPOINT_DISABLE='1')
    # Never the owner's credentials or variables: the tests run against mocks only.
    for key in list(env):
        if key.startswith(('TF_VAR_', 'ARM_', 'MONGODB_ATLAS_', 'AZURE_')):
            del env[key]
    return env


def tf(*args, timeout=600):
    return run('terraform', f'-chdir={TF}', *args, env=tf_env(), timeout=timeout)


def initialised():
    if 'init' not in _cache:
        if not (TF_DIR / 'versions.tf').exists():
            raise AssertionError(f'ARTIFACT_MISSING {TF}/versions.tf')
        PLUGINS.mkdir(parents=True, exist_ok=True)
        result = tf('init', '-backend=false', '-input=false', '-lockfile=readonly', '-no-color')
        assert result.returncode == 0, result.stdout + result.stderr
        _cache['init'] = result
    return _cache['init']


def split_runs():
    """Each run block in a file of its own: Terraform skips the rest of a file after a failed run (DD-INF-17)."""
    shutil.rmtree(SPLIT, ignore_errors=True)
    SPLIT.mkdir(parents=True)
    names = []
    for file in sorted((TF_DIR / 'tests').glob('*.tftest.hcl')):
        parts = re.split(r'(?m)^(?=run ")', file.read_text())
        header, runs = parts[0], parts[1:]
        for block in runs:
            name = re.match(r'run "([^"]+)"', block).group(1)
            stem = file.name.removesuffix('.tftest.hcl')
            (SPLIT / f'{stem}__{name}.tftest.hcl').write_text(header + block)
            names.append(f'{stem}__{name}')
    return names


def terraform_tests():
    """Runs every split test once; returns {file__run: status} and {file__run: state}."""
    if 'tests' not in _cache:
        initialised()
        expected = split_runs()
        result = tf('test', '-json', '-verbose', '-no-color', f'-test-directory={os.path.relpath(SPLIT, TF_DIR)}', timeout=1200)
        statuses, states, errors = {}, {}, {}
        for line in (result.stdout + '\n' + result.stderr).splitlines():  # -json writes error diagnostics to stderr
            try:
                message = json.loads(line)
            except json.JSONDecodeError:
                continue
            key = None
            if '@testfile' in message and '@testrun' in message:
                key = Path(message['@testfile']).name.removesuffix('.tftest.hcl')
            if message.get('type') == 'test_run' and message['test_run'].get('progress') == 'complete':
                statuses[key] = message['test_run'].get('status')
            elif message.get('type') == 'test_state':
                states[key] = message['test_state']
            elif message.get('type') == 'diagnostic':
                detail = message.get('diagnostic', {}).get('detail', '')
                errors.setdefault(key, []).append(f"{message.get('@message', '')}: {detail[:200]}")
        if not statuses:
            raise AssertionError(f'terraform test did not run: {errors.get(None)} {result.stderr[-1000:]}')
        _cache['tests'] = (expected, statuses, states, errors, result)
    return _cache['tests']


def state(run_name):
    _, _, states, errors, _ = terraform_tests()
    key = f'policy__{run_name}'
    if key not in states:
        raise AssertionError(f'no state for {key}: {errors.get(key)}')
    return copy.deepcopy(states[key])


def resources(st, kind):
    found = st.get('values', st).get('root_module', {}).get('resources', [])
    return [r for r in found if r.get('mode') == 'managed' and r['type'] == kind]


def one(st, kind, name=None):
    found = [r for r in resources(st, kind) if name is None or r['name'] == name]
    assert len(found) == 1, f'{kind} {name or ""}: {len(found)} found'
    return found[0]['values']


def app(st, name):
    return one(st, 'azurerm_container_app', name)


ENVIRONMENT_TYPE = 'Microsoft.App/managedEnvironments@'


def environment(st):
    """The Container Apps environment: an azapi resource, since azurerm cannot set its mode (DD-INF4-18)."""
    found = [r['values'] for r in resources(st, 'azapi_resource') if r['values']['type'].startswith(ENVIRONMENT_TYPE)]
    assert len(found) == 1, f'{len(found)} Container Apps environments'
    return found[0]


def env_of(container_app):
    return {e['name']: e for e in container_app['template'][0]['container'][0].get('env', [])}


def guard(fn):
    """A check that raises (a resource missing) reports that as a problem."""
    def wrapped(st):
        try:
            return fn(st)
        except (AssertionError, KeyError, IndexError, TypeError, AttributeError) as exc:
            return [f'{fn.__name__}: {exc!r}']
    wrapped.__name__ = fn.__name__
    return wrapped


# --- main.bicep, the reference -----------------------------------------------------------------------------------------

def bicep_block(name):
    text = read(MAIN_BICEP)
    start = text.index(f"\nresource {name} '")
    end = text.find('\nresource ', start + 1)
    return text[start:end if end > 0 else None]


def bicep_api_env():
    """{name: 'value' | 'secretRef:<name>'} of the production API container."""
    block = bicep_block('api')
    found = {}
    for name, kind, value in re.findall(r"(?m)^\s*\{ name: '([A-Za-z0-9_]+)', (value|secretRef): (.*) \}\s*$", block):
        found[name] = f"secretRef:{value.strip(chr(39))}" if kind == 'secretRef' else value.strip()
    return found


def bicep_routes():
    """[(target, [prefixes])] in order, from the production route configuration."""
    block = bicep_block('routes')
    rules = []
    for chunk in block.split('description:')[1:]:
        prefixes = re.findall(r"match: \{ prefix: '([^']+)' \}", chunk)
        target = re.search(r"containerApp: '([a-z]+)'", chunk).group(1)
        rules.append((target, prefixes))
    return rules


# --- Policy checks -----------------------------------------------------------------------------------------------------

def all_resources(st):
    return st.get('values', st).get('root_module', {}).get('resources', [])


@guard
def check_location(st):
    problems = []
    if one(st, 'azurerm_resource_group')['name'] != 'demo-demo':
        problems.append('resource group is not <prefix>-demo')
    for r in all_resources(st):
        location = r.get('values', {}).get('location')
        # A container app has no location argument: it is computed from its environment, which is checked here.
        if r['type'] in COMPUTED_LOCATION:
            continue
        if r['type'].startswith('azurerm_') and location not in (None, DEMO_LOCATION):
            problems.append(f"{r['address']} at {location}")
    if not resources(st, 'azurerm_resource_group'):
        problems.append('no resource group')
    return problems


@guard
def check_compute(st):
    problems = []
    environment_ = environment(st)
    profiles = environment_['body']['properties'].get('workloadProfiles')
    if profiles != [{'name': 'Consumption', 'workloadProfileType': 'Consumption'}]:
        problems.append(f'workload profiles {profiles}')
    if environment_['name'] != 'demo-apps':
        problems.append(f"environment {environment_['name']}")
    for name in ('api', 'web'):
        if app(st, name).get('workload_profile_name') != 'Consumption':
            problems.append(f'{name} is not on the Consumption profile')
    for kind in ('azurerm_kubernetes_cluster',):
        if resources(st, kind):
            problems.append(f'{kind} present')
    return problems


@guard
def check_apps(st):
    problems = []
    limits = {'api': (0.5, '1Gi'), 'web': (0.25, '0.5Gi')}
    probes = {'api': ('/api/v1/health/live', '/api/v1/health/ready'), 'web': ('/', '/')}
    for name in ('api', 'web'):
        a = app(st, name)
        if a['revision_mode'] != 'Single':
            problems.append(f"{name} revision mode {a['revision_mode']}")
        ingress = a['ingress'][0]
        if (ingress.get('external_enabled'), ingress.get('target_port'), ingress.get('allow_insecure_connections')) != (True, 8080, False):
            problems.append(f'{name} ingress {ingress.get("external_enabled")} {ingress.get("target_port")} {ingress.get("allow_insecure_connections")}')
        template = a['template'][0]
        if (template.get('min_replicas'), template.get('max_replicas')) != (0, 2):
            problems.append(f"{name} replicas {template.get('min_replicas')}-{template.get('max_replicas')}")
        container = template['container'][0]
        if (container['cpu'], container['memory']) != limits[name]:
            problems.append(f"{name} resources {container['cpu']}/{container['memory']}")
        seen = (container['liveness_probe'][0].get('path'), container['readiness_probe'][0].get('path'))
        if seen != probes[name] or {p[0]['port'] for p in (container['liveness_probe'], container['readiness_probe'])} != {8080}:
            problems.append(f'{name} probes {seen}')
        identity = a['identity'][0]
        if identity['type'] != 'UserAssigned' or IDENTITY_ID not in identity.get('identity_ids', []):
            problems.append(f'{name} does not run as the <prefix>-apps identity')
    return problems


@guard
def check_images(st):
    problems = []
    if resources(st, 'azurerm_container_registry'):
        problems.append('an Azure Container Registry exists')
    for name in ('api', 'web'):
        a = app(st, name)
        image = a['template'][0]['container'][0]['image']
        if not re.fullmatch(rf'ghcr\.io/{OWNER}/resumiser-{name}@sha256:[0-9a-f]{{64}}', image):
            problems.append(f'{name} image {image}')
        if a.get('registry'):
            problems.append(f'{name} has registry credentials {a["registry"]}')
    return problems


@guard
def check_storage(st):
    problems = []
    account = one(st, 'azurerm_storage_account')
    expected = {'name': 'demostore', 'account_tier': 'Standard', 'account_replication_type': 'LRS', 'account_kind': 'StorageV2',
                'allow_nested_items_to_be_public': False, 'https_traffic_only_enabled': True, 'min_tls_version': 'TLS1_2',
                'shared_access_key_enabled': True}
    for key, value in expected.items():
        if account.get(key) != value:
            problems.append(f'storage {key}={account.get(key)}')
    blob = (account.get('blob_properties') or [{}])[0]
    if blob.get('versioning_enabled') or blob.get('change_feed_enabled') or blob.get('restore_policy'):
        problems.append('versioning, change feed or point-in-time restore is on')
    for policy in ('delete_retention_policy', 'container_delete_retention_policy'):
        days = (blob.get(policy) or [{}])[0].get('days')
        if not days or days < 1:
            problems.append(f'{policy} {days}')
    containers = resources(st, 'azurerm_storage_container')
    if {c['values']['name'] for c in containers} != CONTAINERS:
        problems.append(f"containers {sorted(c['values']['name'] for c in containers)}")
    for c in containers:
        if c['values'].get('container_access_type') != 'private':
            problems.append(f"{c['values']['name']} access {c['values'].get('container_access_type')}")
    for kind in ('azurerm_storage_container_immutability_policy', 'azurerm_storage_management_policy'):
        if resources(st, kind):
            problems.append(f'{kind} present')
    return problems


@guard
def check_vault(st):
    problems = []
    vault = one(st, 'azurerm_key_vault')
    expected = {'name': 'demo-vault', 'sku_name': 'standard', 'rbac_authorization_enabled': True, 'purge_protection_enabled': False,
                'location': DEMO_LOCATION}
    for key, value in expected.items():
        if vault.get(key) != value:
            problems.append(f'vault {key}={vault.get(key)}')
    key = one(st, 'azurerm_key_vault_key')
    if (key['name'], key['key_type'], key['key_size'], sorted(key['key_opts'])) != ('data-protection', 'RSA', 2048, ['unwrapKey', 'wrapKey']):
        problems.append(f"ring key {key['name']} {key['key_type']} {key['key_size']} {key['key_opts']}")
    return problems


@guard
def check_roles(st):
    problems = []
    vault_id = one(st, 'azurerm_key_vault')['id']
    assignments = [r['values'] for r in resources(st, 'azurerm_role_assignment')]
    for role, principal in (('Key Vault Crypto User', IDENTITY_PRINCIPAL), ('Key Vault Secrets User', IDENTITY_PRINCIPAL), ('Key Vault Administrator', OPERATOR)):
        if not any(a.get('role_definition_name') == role and a.get('principal_id') == principal and a.get('scope') == vault_id for a in assignments):
            problems.append(f'{role} not assigned to {principal} on the vault')
    return problems


@guard
def check_secrets(st):
    problems = []
    secrets = resources(st, 'azurerm_key_vault_secret')
    if {s['values']['name'] for s in secrets} != SECRETS:
        problems.append(f"vault secrets {sorted(s['values']['name'] for s in secrets)}")
    api = app(st, 'api')
    refs = {s['name']: s for s in api.get('secret') or []}
    if set(refs) != SECRETS:
        problems.append(f'api secrets {sorted(refs)}')
    for name, secret in refs.items():
        if secret.get('value') or secret.get('identity') != IDENTITY_ID or secret.get('key_vault_secret_id') != f'{VAULT_URI}secrets/{name}':
            problems.append(f'api secret {name} is not a Key Vault reference through the identity')
    if app(st, 'web').get('secret'):
        problems.append('web has secrets')
    anthropic = [s['values'] for s in secrets if s['values']['name'] == 'anthropic-api-key']
    if anthropic and anthropic[0].get('value') != 'disabled':
        problems.append('the CV-import key is not the placeholder "disabled" when anthropic_api_key is empty')
    return problems


@guard
def check_atlas(st):
    problems = []
    cluster = one(st, 'mongodbatlas_advanced_cluster')
    region = cluster['replication_specs'][0]['region_configs'][0]
    seen = (cluster['cluster_type'], region['provider_name'], region['backing_provider_name'], region['electable_specs']['instance_size'], region['region_name'])
    if seen != ('REPLICASET', 'TENANT', 'AZURE', 'M0', 'EUROPE_WEST'):
        problems.append(f'Atlas cluster {seen}')
    if cluster.get('termination_protection_enabled'):
        problems.append('termination protection blocks down.sh')
    project = one(st, 'mongodbatlas_project')
    if project['org_id'] != '0123456789abcdef01234567':
        problems.append('Atlas project not in atlas_org_id')
    access = [r['values'] for r in resources(st, 'mongodbatlas_project_ip_access_list')]
    if [a.get('cidr_block') for a in access] != ['0.0.0.0/0']:
        problems.append(f"Atlas network access {[a.get('cidr_block') for a in access]}")
    user = one(st, 'mongodbatlas_database_user')
    roles = [(r['role_name'], r['database_name']) for r in user['roles']]
    if user['auth_database_name'] != 'admin' or roles != [('readWrite', 'resumebuilder')]:
        problems.append(f"database user {user['auth_database_name']} {roles}")
    if [(s['type'], s['name']) for s in user.get('scopes') or []] != [('CLUSTER', cluster['name'])]:
        problems.append('database user is not scoped to the cluster')
    return problems


NETWORK_TYPES = ('azurerm_virtual_network', 'azurerm_subnet', 'azurerm_public_ip', 'azurerm_lb', 'azurerm_nat_gateway',
                 'azurerm_network_security_group')


@guard
def check_network(st):
    """INF-02 (ADR-058 Amendment 1): no network of our own, so no billed load balancer or public IPs."""
    problems = []
    for kind in NETWORK_TYPES:
        if resources(st, kind):
            problems.append(f'{kind} present (billed network, INF-02)')
    properties = environment(st)['body']['properties']
    for key in ('vnetConfiguration', 'infrastructureResourceGroup'):
        if properties.get(key):
            problems.append(f'environment {key}={properties.get(key)}')
    return problems


@guard
def check_routes(st):
    problems = []
    routes = [r['values'] for r in resources(st, 'azapi_resource') if r['values']['type'].startswith('Microsoft.App/managedEnvironments/httpRouteConfigs@')]
    assert len(routes) == 1, f'{len(routes)} route configurations'
    route = routes[0]
    if route['name'] != 'public' or route['type'] != 'Microsoft.App/managedEnvironments/httpRouteConfigs@2025-07-01':
        problems.append(f"route config {route['name']} {route['type']}")
    if route['parent_id'] != environment(st)['id']:
        problems.append('route config is not on the environment')
    properties = route['body']['properties']
    if properties.get('customDomains'):
        problems.append('the demo has no custom domain')
    seen = [(rule['targets'][0]['containerApp'], [m['match']['prefix'] for m in rule['routes']]) for rule in properties['rules']]
    if seen != bicep_routes():
        problems.append(f'route rules {seen} differ from main.bicep {bicep_routes()}')
    return problems


@guard
def check_api_settings(st):
    problems = []
    env = env_of(app(st, 'api'))
    production = bicep_api_env()
    # INF-02 (DD-INF2-05): the one named difference from production is the second trusted network.
    if set(env) != set(production) | {'ReverseProxy__TrustedNetworks__1'}:
        problems.append(f'API settings differ from main.bicep: missing {sorted(set(production) - set(env))}, extra {sorted(set(env) - set(production))}')
    for name, reference in production.items():
        if reference.startswith('secretRef:') and env.get(name, {}).get('secret_name') != reference.split(':', 1)[1]:
            problems.append(f'{name} is not secret {reference}')
    expected = {
        'ASPNETCORE_ENVIRONMENT': 'Production',
        'Accounts__PublicBaseUrl': f'https://public.{DEFAULT_DOMAIN}',
        'Accounts__DataProtection__BlobContainer': 'dataprotection',
        'Accounts__DataProtection__KeyVaultKeyId': one(st, 'azurerm_key_vault_key')['versionless_id'],
        'Accounts__DataProtection__ManagedIdentityClientId': IDENTITY_CLIENT,
        # INF-02 (DD-INF2-02): no subnet to name, so the ingress is trusted from every address, IPv4 and IPv6.
        'ReverseProxy__TrustedNetworks__0': '0.0.0.0/0',
        'ReverseProxy__TrustedNetworks__1': '::/0',
        'Email__Smtp__EnableSsl': 'true',
    }
    for name, value in expected.items():
        if env.get(name, {}).get('value') != value:
            problems.append(f"{name}={env.get(name, {}).get('value')}")
    if env_of(app(st, 'web')):
        problems.append('web has environment variables')
    return problems


@guard
def check_email_acs(st):
    problems = []
    if one(st, 'azurerm_email_communication_service')['data_location'] != 'Europe':
        problems.append('e-mail service data location')
    domain = one(st, 'azurerm_email_communication_service_domain')
    if (domain['name'], domain['domain_management']) != ('AzureManagedDomain', 'AzureManaged'):
        problems.append(f"domain {domain['name']} {domain['domain_management']}")
    communication = one(st, 'azurerm_communication_service')
    if communication['data_location'] != 'Europe' or communication['name'] != 'demo-communication':
        problems.append('communication service')
    association = one(st, 'azurerm_communication_service_email_domain_association')
    if association['communication_service_id'] != communication['id'] or association['email_service_domain_id'] != domain['id']:
        problems.append('the managed domain is not connected')
    application = one(st, 'azuread_application')
    principal = one(st, 'azuread_service_principal')
    one(st, 'azuread_application_password')
    if principal['client_id'] != application['client_id']:
        problems.append('service principal of another application')
    # INF-04 review R1: the workstation and the workflow both own it, whoever applies (entra_owner_ids).
    for kind, owned in (('application', application), ('service principal', principal)):
        if sorted(owned.get('owners') or []) != sorted({OPERATOR, EXTRA_OWNER}):
            problems.append(f"SMTP {kind} owners {owned.get('owners')}")
    roles = [r['values'] for r in resources(st, 'azurerm_role_assignment') if r['values'].get('role_definition_name') == 'Communication and Email Service Owner']
    if [(r['scope'], r['principal_id']) for r in roles] != [(communication['id'], principal['object_id'])]:
        problems.append('the SMTP application has no send role on the communication service')
    usernames = [r['values'] for r in resources(st, 'azapi_resource') if r['values']['type'].startswith('Microsoft.Communication/communicationServices/smtpUsernames@')]
    assert len(usernames) == 1, f'{len(usernames)} SMTP usernames'
    smtp = usernames[0]
    if smtp['parent_id'] != communication['id'] or smtp['body']['properties']['entraApplicationId'] != application['client_id']:
        problems.append('SMTP username not linked to the application')
    env = env_of(app(st, 'api'))
    expected = {'Email__Smtp__Host': 'smtp.azurecomm.net', 'Email__Smtp__Port': '587', 'Email__Smtp__Username': smtp['body']['properties']['username'],
                'Email__Smtp__Sender': 'DoNotReply@abcd1234.azurecomm.net'}
    for name, value in expected.items():
        if env.get(name, {}).get('value') != value:
            problems.append(f"{name}={env.get(name, {}).get('value')}")
    return problems


@guard
def check_logs(st):
    problems = []
    workspace = one(st, 'azurerm_log_analytics_workspace')
    if (workspace['name'], workspace['sku'], workspace['retention_in_days']) != ('demo-logs', 'PerGB2018', 30):
        problems.append(f"workspace {workspace['name']} {workspace['sku']} {workspace['retention_in_days']}")
    if not workspace.get('daily_quota_gb') or not 0 < workspace['daily_quota_gb'] <= 0.16:
        problems.append(f"daily cap {workspace.get('daily_quota_gb')}")
    logs = environment(st)['body']['properties'].get('appLogsConfiguration') or {}
    if logs.get('destination') != 'log-analytics' or (logs.get('logAnalyticsConfiguration') or {}).get('customerId') != workspace['workspace_id']:
        problems.append('environment logs do not go to the workspace')
    for kind in FORBIDDEN_TYPES:
        if resources(st, kind):
            problems.append(f'{kind} present (not in the demo profile)')
    return problems


@guard
def check_budget(st):
    """One budget over the demo group (INF-02: without a custom VNet there is no platform group)."""
    problems = []
    if resources(st, 'azurerm_consumption_budget_resource_group'):
        problems.append('a resource-group budget does not see the platform group')
    budget = one(st, 'azurerm_consumption_budget_subscription')
    if budget['subscription_id'] != '/subscriptions/00000000-0000-4000-8000-000000000000':
        problems.append(f"budget on {budget['subscription_id']}")
    if budget['amount'] != 10 or budget['time_grain'] != 'Monthly':
        problems.append(f"budget {budget['amount']} {budget['time_grain']}")
    dimensions = [d for f in budget.get('filter') or [] for d in f.get('dimension') or []]
    scope = sorted(v for d in dimensions if d['name'] == 'ResourceGroupName' and d.get('operator', 'In') == 'In' for v in d['values'])
    if scope != ['demo-demo'] or len(dimensions) != 1:
        problems.append(f'budget scope {scope}')
    if not re.fullmatch(r'\d{4}-\d{2}-01T00:00:00Z', budget['time_period'][0]['start_date']):
        problems.append(f"budget start {budget['time_period'][0]['start_date']}")
    notes = sorted((n['threshold'], n.get('threshold_type'), tuple(n.get('contact_emails') or ())) for n in budget['notification'])
    if notes != [(50, 'Actual', ('owner@example.invalid',)), (100, 'Actual', ('owner@example.invalid',))]:
        problems.append(f'budget notifications {notes}')
    return problems


@guard
def check_environment_mode(st):
    """DD-INF4-18: an environment created without a mode is an Express one, which refuses Key Vault references and
    Azure Monitor logs. azurerm cannot set the mode, so the environment is an azapi resource on an API that can."""
    problems = []
    if resources(st, 'azurerm_container_app_environment'):
        problems.append('azurerm_container_app_environment present: it cannot set the mode, so Azure makes it Express')
    environment_ = environment(st)
    if environment_['type'] != f'{ENVIRONMENT_TYPE}2026-07-01':
        problems.append(f"environment API {environment_['type']}")
    mode = environment_['body']['properties'].get('environmentMode')
    if mode != 'WorkloadProfiles':
        problems.append(f'environment mode {mode}')
    for name in ('api', 'web'):
        if app(st, name).get('container_app_environment_id') != environment_['id']:
            problems.append(f'{name} is not in the environment')
    return problems


CHECKS = [check_location, check_environment_mode, check_compute, check_apps, check_images, check_storage, check_vault, check_roles, check_secrets,
          check_atlas, check_network, check_routes, check_api_settings, check_email_acs, check_logs, check_budget]


def values_of(st, kind, name=None):
    return one(st, kind, name)


def _set(st, kind, name, path, value):
    target = values_of(st, kind, name)
    for key in path[:-1]:
        target = target[key]
    target[path[-1]] = value
    return st


def _env(st, name, value=None, drop=False):
    container = app(st, 'api')['template'][0]['container'][0]
    container['env'] = [e for e in container['env'] if e['name'] != name] if drop else [dict(e, value=value) if e['name'] == name else e for e in container['env']]
    return st


def _drop_route(st, prefix):
    route = [r['values'] for r in resources(st, 'azapi_resource') if r['values']['type'].startswith('Microsoft.App/managedEnvironments/httpRouteConfigs@')][0]
    for rule in route['body']['properties']['rules']:
        rule['routes'] = [m for m in rule['routes'] if m['match']['prefix'] != prefix]
    return st


def _edit(items, **changes):
    if not items:
        raise AssertionError('nothing to mutate')
    for item in items:
        item.update(changes)


def module(st):
    return st.get('values', st).setdefault('root_module', {})


def _add(st, kind, values):
    module(st).setdefault('resources', []).append({'address': f'{kind}.extra', 'mode': 'managed', 'type': kind, 'name': 'extra', 'values': values})
    return st


def _drop(st, kind, name=None):
    found = module(st).get('resources', [])
    if not [r for r in found if r['type'] == kind]:
        raise AssertionError(f'{kind}: nothing to drop')
    module(st)['resources'] = [r for r in found if not (r['type'] == kind and (name is None or r['name'] == name or r['values'].get('name') == name))]
    return st


MUTATIONS = {
    check_location: lambda st: _set(st, 'azurerm_storage_account', None, ('location',), 'westeurope'),
    check_environment_mode: lambda st: environment(st)['body']['properties'].update(environmentMode='Express') or st,
    check_compute: lambda st: environment(st)['body']['properties'].update(
        workloadProfiles=[{'name': 'Consumption', 'workloadProfileType': 'Consumption'}, {'name': 'd4', 'workloadProfileType': 'D4'}]) or st,
    check_apps: lambda st: _set(st, 'azurerm_container_app', 'api', ('template', 0, 'min_replicas'), 1),
    check_images: lambda st: _set(st, 'azurerm_container_app', 'web', ('template', 0, 'container', 0, 'image'), f'ghcr.io/{OWNER}/resumiser-web:demo'),
    check_storage: lambda st: _set(st, 'azurerm_storage_account', None, ('account_replication_type',), 'GRS'),
    check_vault: lambda st: _set(st, 'azurerm_key_vault', None, ('rbac_authorization_enabled',), False),
    check_roles: lambda st: _edit([r['values'] for r in resources(st, 'azurerm_role_assignment') if r['values'].get('role_definition_name') == 'Key Vault Secrets User'],
                                  role_definition_name='Reader') or st,
    check_secrets: lambda st: _edit([s for s in app(st, 'api')['secret'] if s['name'] == 'mongo-connection'], value='inline', key_vault_secret_id=None) or st,
    check_atlas: lambda st: _set(st, 'mongodbatlas_advanced_cluster', None, ('replication_specs', 0, 'region_configs', 0, 'electable_specs', 'instance_size'), 'M10'),
    check_network: lambda st: _add(st, 'azurerm_public_ip', {'name': 'demo-ingress'}),
    check_routes: lambda st: _drop_route(st, '/mcp'),
    check_api_settings: lambda st: _env(st, 'ReverseProxy__TrustedNetworks__1', drop=True),
    check_email_acs: lambda st: _env(st, 'Email__Smtp__Host', 'smtp.example.invalid'),
    check_logs: lambda st: _add(st, 'azurerm_application_insights', {'name': 'demo-insights'}),
    check_budget: lambda st: _set(st, 'azurerm_consumption_budget_subscription', None, ('filter',), []),
}

# A credential in a Mongo URI is a literal password; a template's `%s` or `${...}` placeholder is not (green, test-results).
SECRET_PATTERN = re.compile(r'(AccountKey=[A-Za-z0-9+/]{20}|mongodb(\+srv)?://[^"\s/:%$]*:[^"\s@/%$]+@|sk-ant-[A-Za-z0-9_-]{10}|-----BEGIN|'
                            r'gh[pousr]_[A-Za-z0-9]{30}|github_pat_[A-Za-z0-9_]{20})')


def check_no_secret_values(text):
    return [m.group(0)[:20] for m in SECRET_PATTERN.finditer(text)]


def hcl_blocks(text, kind):
    """{label: body} for top-level `kind "label" { ... }` blocks (no nested braces in strings are assumed)."""
    blocks = {}
    for match in re.finditer(rf'(?m)^{kind} "([^"]+)" \{{', text):
        depth, i = 0, match.end() - 1
        while True:
            depth += {'{': 1, '}': -1}.get(text[i], 0)
            i += 1
            if depth == 0:
                break
        blocks[match.group(1)] = text[match.end():i - 1]
    return blocks


# --- Scripts with stub binaries ----------------------------------------------------------------------------------------

STUB_TERRAFORM = r'''#!/usr/bin/env bash
echo "terraform $*" >> "$STUB_LOG"
args=" $* "
case "$args" in
  *" init "*) echo "ARM_USE_OIDC=${ARM_USE_OIDC:-} ARM_CLIENT_ID=${ARM_CLIENT_ID:-}" >> "$STUB_LOG";;
  *" console "*) cat >/dev/null; printf '"%s"\n' "$(printf '%s' "$STUB_INPUTS" | sed 's/"/\\"/g')";;
  *" output -raw resource_group_name "*) echo demo-demo;;
  *" output -raw key_vault_name "*) echo demo-vault;;
  *" output -raw public_origin "*) printf '%s\n' "${STUB_ORIGIN-https://public.example.invalid}";;
  *" apply "*) cat "$STUB_TFDIR/images.auto.tfvars.json" >> "$STUB_LOG"; exit "${STUB_APPLY_EXIT:-0}";;
  *" destroy "*) exit 0;;
  *) exit 0;;
esac
'''
STUB_AZ = r'''#!/usr/bin/env bash
echo "az $*" >> "$STUB_LOG"
case " $* " in
  *" rest "*api.loganalytics.io*)
    n=$(( $(cat "$STUB_LOG.count" 2>/dev/null || echo 0) + 1 )); echo "$n" > "$STUB_LOG.count"
    rows_var=STUB_LOG_ROWS_$n; rows=${!rows_var:-${STUB_LOG_ROWS:-[]}}
    printf '{"tables": [{"name": "PrimaryResult", "columns": [{"name": "TraceId"}, {"name": "ClientIp"}], "rows": %s}]}' "$rows";;
  *" storage account show "*--query\ id*) echo "/subscriptions/00000000-0000-4000-8000-000000000000/resourceGroups/demo-tfstate/providers/Microsoft.Storage/storageAccounts/demotfstate";;
  *" account show "*tenantId*) echo "11111111-1111-4111-8111-111111111111";;
  *" account show "*) [[ -n ${STUB_SUBSCRIPTION:-} ]] || exit 1; echo "$STUB_SUBSCRIPTION";;
  *" login "*) [[ ${STUB_LOGIN_EXIT:-0} == 0 ]] || echo "ERROR: AADSTS700213: No matching federated identity record found for presented assertion subject" >&2
    [[ ${STUB_LOGIN_LEAK:-0} == 0 ]] || echo "DEBUG: request $*" >&2; exit "${STUB_LOGIN_EXIT:-0}";;
  *" ad signed-in-user show "*) echo "77777777-7777-4777-8777-777777777777";;
  *" ad app list "*-smtp*-o\ tsv*) if [[ ${STUB_SMTP_APP:-0} == 1 ]]; then printf 'aaaaaaaa-0000-4000-8000-000000000001\naaaaaaaa-0000-4000-8000-000000000002\n'; fi;;
  *" ad app list "*-smtp*-o\ json*) if [[ ${STUB_SMTP_APP:-0} == 1 ]]; then echo '{"id": "aaaaaaaa-0000-4000-8000-000000000001", "appId": "aaaaaaaa-0000-4000-8000-000000000002"}'; else echo null; fi;;
  *" ad sp list "*aaaaaaaa-0000-4000-8000-000000000002*) if [[ ${STUB_SMTP_SP_EXIT:-0} != 0 ]]; then exit "$STUB_SMTP_SP_EXIT"; fi; echo "aaaaaaaa-0000-4000-8000-000000000003";;
  *" ad app owner list "*|*" ad sp owner list "*) echo "${STUB_SMTP_OWNED:-0}";;
  *" ad app list "*) if [[ ${STUB_EXISTING:-0} == 1 ]]; then echo "66666666-6666-4666-8666-666666666666"; fi;;
  *" ad app create "*) echo "66666666-6666-4666-8666-666666666666";;
  *" ad sp list "*) if [[ ${STUB_EXISTING:-0} == 1 ]]; then echo "88888888-8888-4888-8888-888888888888"; fi;;
  *" ad sp create "*) echo "88888888-8888-4888-8888-888888888888";;
  *" federated-credential list "*) printf '%s' "${STUB_FEDERATED:-[]}";;
  *" role assignment list "*|*" ad app permission list "*) [[ ${STUB_EXISTING:-0} == 1 ]] && echo 1 || echo 0;;
  *" resource show "*) echo '{"latest": "rev-1", "ready": "rev-1", "provisioning": "Succeeded"}';;
  *" keyvault list-deleted "*) echo "${STUB_DELETED_VAULTS:-0}";;
  *" group exists "*) echo "${STUB_GROUP_EXISTS:-false}";;
esac
'''
STUB_DOCKER = r'''#!/usr/bin/env bash
echo "docker $*" >> "$STUB_LOG"
case " $* " in
  *" imagetools inspect "*ghcr.io/*/resumiser-api*) echo '{"digest": "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"}';;
  *" imagetools inspect "*ghcr.io/*/resumiser-web*) echo '{"digest": "sha256:bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"}';;
  *" login "*) cat >/dev/null;;
  *" build "*) echo "sha256:cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc";;
esac
exit 0
'''
STUB_CURL = r'''#!/usr/bin/env bash
# Answers like curl -sS -w '...%{http_code}': the body (token request only), then the status.
echo "curl $*" >> "$STUB_LOG"
[[ -z ${STUB_CURL_EXIT:-} ]] || exit "$STUB_CURL_EXIT"
public=401; [[ ${STUB_PUBLIC:-0} == 1 ]] && public=200
case " $* " in
  *ghcr.io/token*) printf '{"token": "anonymous-registry-token"}\n%s' "${STUB_TOKEN_CODE:-200}";;
  *ghcr.io/v2/*) printf '%s' "${STUB_MANIFEST_CODE:-$public}";;
  *AzureADTokenExchange*) [[ ${STUB_OIDC_EXIT:-0} == 0 ]] || exit "$STUB_OIDC_EXIT"; printf '{"value": "github-oidc-jwt-stub"}';;
esac
exit 0
'''
STUB_GH = r'''#!/usr/bin/env bash
echo "gh $*" >> "$STUB_LOG"
case " $* " in
  *" auth token "*) echo "gh-cli-stub-token";;
  *" secret set "*) { printf '%s=' "$3"; cat; echo; } >> "$STUB_LOG.stdin";;
  *" --paginate "*deployment-branch-policies*) printf '%b' "${STUB_POLICIES:-}";;
  *actions/oidc/customization/sub*) if [[ -n ${STUB_OIDC_SUB:-} ]]; then printf '%s' "$STUB_OIDC_SUB"; else echo '{"use_default": true}'; fi;;
esac
exit 0
'''
STUB_TEST = r'''#!/usr/bin/env bash
echo "test.sh $*" >> "$STUB_LOG"
'''
REAL_TOOLS = ('bash', 'env', 'git', 'jq', 'cat', 'sed', 'grep', 'awk', 'tr', 'cut', 'head', 'tail', 'mktemp', 'rm', 'mkdir', 'dirname',
              'basename', 'date', 'sleep', 'printf', 'seq', 'sort', 'uniq', 'wc', 'tee', 'cp', 'mv', 'ls', 'readlink', 'realpath', 'id',
              'chmod', 'timeout', 'python3', 'uname', 'touch', 'tput')


class StubWorld:
    """A temporary checkout layout: scripts/demo/<script> are the real files, scripts/release is the real folder, and
    every external tool is a stub that logs its arguments. PATH holds only real coreutils and the stubs."""

    def __init__(self, missing=(), replace_test=False, real_terraform=False, backend=True, keep_backend_block=False):
        self.tmp = tempfile.TemporaryDirectory()
        base = Path(self.tmp.name)
        self.root = base / 'checkout'
        (self.root / 'scripts/demo').mkdir(parents=True)
        (self.root / 'infrastructure/terraform').mkdir(parents=True)
        (self.root / 'scripts/release').symlink_to(ROOT / 'scripts/release')
        for script in SCRIPTS:
            target = self.root / 'scripts/demo' / script
            if script == 'test.sh' and replace_test:
                target.write_text(STUB_TEST)
                target.chmod(0o755)
            elif (ROOT / 'scripts/demo' / script).exists():
                target.symlink_to(ROOT / 'scripts/demo' / script)
        subprocess.run(['git', 'init', '-q', str(self.root)], check=True)
        subprocess.run(['git', '-C', str(self.root), '-c', 'user.name=t', '-c', 'user.email=t@example.invalid', 'commit', '-q', '--allow-empty', '-m', 'stub'], check=True)
        self.bin = base / 'bin'
        self.bin.mkdir()
        for tool in REAL_TOOLS:
            found = shutil.which(tool)
            if found:
                (self.bin / tool).symlink_to(found)
        if real_terraform:
            # The module without anyone's terraform.tfvars, with the providers already installed (DD-INF-17).
            initialised()
            module = self.root / 'infrastructure/terraform'
            for file in list(TF_DIR.glob('*.tf')) + [TF_DIR / '.terraform.lock.hcl']:
                shutil.copy(file, module / file.name)
            # INF-04: the state backend would reach Azure; these tests need only Terraform's input handling.
            versions = module / 'versions.tf'
            if not keep_backend_block:
                versions.write_text(re.sub(r'(?ms)^  backend "azurerm" \{.*?^  \}\n', '', versions.read_text()))
            (module / '.terraform').symlink_to(TF_DIR / '.terraform')
            (self.bin / 'terraform').symlink_to(shutil.which('terraform'))
        for name, body in (('terraform', STUB_TERRAFORM), ('az', STUB_AZ), ('docker', STUB_DOCKER), ('curl', STUB_CURL), ('gh', STUB_GH)):
            if name in missing or (name == 'terraform' and real_terraform):
                continue
            (self.bin / name).write_text(body)
            (self.bin / name).chmod(0o755)
        self.log = base / 'calls.log'
        self.log.touch()
        if backend:
            (self.root / 'infrastructure/terraform/backend.hcl').write_text('resource_group_name = "demo-tfstate"\n')

    def run(self, script, *args, stdin='', **env):
        environment = {
            'PATH': str(self.bin), 'HOME': self.tmp.name, 'STUB_LOG': str(self.log), 'STUB_TFDIR': str(self.root / 'infrastructure/terraform'),
            'STUB_INPUTS': json.dumps({'subscription_id': '00000000-0000-4000-8000-000000000000', 'prefix': 'demo', 'github_owner': OWNER,
                                       'location': DEMO_LOCATION}),
            'STUB_SUBSCRIPTION': '00000000-0000-4000-8000-000000000000',
            'MONGODB_ATLAS_PUBLIC_API_KEY': 'stub-public', 'MONGODB_ATLAS_PRIVATE_API_KEY': 'stub-private-key-value',
            'GHCR_TOKEN': 'stub-ghcr-token-value', 'DEMO_RETRY_DELAY': '0', 'DEMO_REVISION_TIMEOUT': '5',
            'TF_PLUGIN_CACHE_DIR': str(PLUGINS), 'CHECKPOINT_DISABLE': '1',
        }
        environment.update(env)
        environment = {k: v for k, v in environment.items() if v is not None}
        result = subprocess.run(['bash', str(self.root / 'scripts/demo' / script), *[a for a in args if a is not None]], input=stdin, env=environment,
                                capture_output=True, text=True, timeout=120, cwd=self.tmp.name)
        return result, self.log.read_text()

    def close(self):
        self.tmp.cleanup()


class FakeLogin(http.server.BaseHTTPRequestHandler):
    """The API's per-address login limit (10 a minute), keyed either on the TCP peer (an ingress that appends the real
    address) or on the forwarded header (an ingress that passes a forged one through)."""
    key_on_header = False
    status = None  # a fixed answer instead of 401/429
    trace = None  # a fixed traceId instead of a fresh one per request
    counts = {}

    def do_GET(self):
        self.send_response(200)
        self.send_header('Set-Cookie', 'XSRF-TOKEN=probe; Path=/')
        self.send_header('Content-Type', 'application/json')
        self.end_headers()
        self.wfile.write(b'{"authenticated": false}')

    def do_POST(self):
        length = int(self.headers.get('Content-Length', 0))
        self.rfile.read(length)
        key = self.headers.get('X-Forwarded-For', '') if self.key_on_header else self.client_address[0]
        FakeLogin.counts[key] = FakeLogin.counts.get(key, 0) + 1
        total = sum(FakeLogin.counts.values())
        trace = FakeLogin.trace if FakeLogin.trace is not None else f'00-{total:032x}-{total:016x}-00'
        self.send_response(FakeLogin.status or (429 if FakeLogin.counts[key] > 10 else 401))
        self.send_header('Content-Type', 'application/problem+json')
        self.end_headers()
        self.wfile.write(json.dumps({'status': 401, 'code': 'invalid_credentials', 'traceId': trace}).encode())

    def log_message(self, *args):
        pass


class Http503(http.server.BaseHTTPRequestHandler):
    def do_GET(self):
        self.send_response(503)
        self.end_headers()

    def log_message(self, *args):
        pass


# --- Tests -------------------------------------------------------------------------------------------------------------

class TerraformDemoTests(unittest.TestCase):
    def test_td00_toolchain(self):
        initialised()
        fmt = tf('fmt', '-check', '-recursive', '-no-color')
        self.assertEqual((fmt.returncode, fmt.stdout.strip()), (0, ''), fmt.stderr)
        validate = tf('validate', '-no-color', '-json')
        report = json.loads(validate.stdout)
        self.assertTrue(report['valid'], validate.stdout)
        self.assertEqual(report['warning_count'], 0, validate.stdout)
        pins = dict(re.findall(r'source\s*=\s*"([^"]+)"\s*\n\s*version\s*=\s*"= (\d+\.\d+\.\d+)"', read(f'{TF}/versions.tf')))
        self.assertEqual(set(pins), {'hashicorp/azurerm', 'Azure/azapi', 'hashicorp/azuread', 'mongodb/mongodbatlas', 'hashicorp/random', 'hashicorp/time'})
        self.assertTrue(pins['hashicorp/azurerm'].startswith('4.'), 'the task fixes azurerm 4.x (DD-INF-02)')
        locked = dict(re.findall(r'provider "registry\.terraform\.io/([^"]+)" \{\s*\n\s*version\s*=\s*"([^"]+)"', read(f'{TF}/.terraform.lock.hcl')))
        self.assertEqual({k.lower(): v for k, v in locked.items()}, {k.lower(): v for k, v in pins.items()})
        # DD-INF4-18 review R1: the environment's sensitive_body is a write-only argument, which needs Terraform 1.11.
        self.assertRegex(read(f'{TF}/versions.tf'), r'required_version\s*=\s*">= 1\.11\.0"')
        self.assertIn('Terraform **1.11 or newer**', read(f'{TF}/README.md'))
        # The workspace key stays out of the state and the plan: in sensitive_body, not in body (mocked state cannot show it).
        environment_block = re.search(r'(?ms)^resource "azapi_resource" "environment" \{\n(.*?)^\}', read(f'{TF}/main.tf'))
        self.assertIsNotNone(environment_block, 'no azapi_resource.environment')
        body, sensitive = re.search(r'(?ms)^  body = \{(.*?)^  \}\n  sensitive_body = \{(.*?)^  \}', environment_block.group(1)).groups()
        self.assertNotIn('primary_shared_key', body)
        self.assertRegex(sensitive, r'logAnalyticsConfiguration\s*=\s*\{\s*sharedKey\s*=\s*azurerm_log_analytics_workspace\.this\.primary_shared_key\s*\}')
        # INF-04: an active partial azurerm backend; its values come from backend.hcl (bootstrap.sh or the workflow).
        backend = re.search(r'(?ms)^  backend "azurerm" \{(.*?)^  \}', read(f'{TF}/versions.tf'))
        self.assertIsNotNone(backend, 'no active backend "azurerm" block')
        self.assertEqual(['use_azuread_auth'], re.findall(r'(?m)^\s*([a-z_]+)\s*=', backend.group(1)))
        self.assertRegex(backend.group(1), r'use_azuread_auth\s*=\s*true')

    def test_td01_terraform_tests_pass(self):
        expected, statuses, _, errors, result = terraform_tests()
        self.assertGreaterEqual(len(expected), 26, expected)
        failed = {name: (statuses.get(name), errors.get(name)) for name in expected if statuses.get(name) != 'pass'}
        self.assertEqual({}, failed, result.stderr[-2000:])

    def test_td02_policy_holds(self):
        st = state('acs')
        for check in CHECKS:
            with self.subTest(check=check.__name__):
                self.assertEqual([], check(st))

    def test_td03_each_check_fails_on_a_mutated_state(self):
        for check in CHECKS:
            with self.subTest(check=check.__name__):
                try:
                    mutated = MUTATIONS[check](state('acs'))
                except (AssertionError, KeyError, IndexError, TypeError) as exc:
                    self.fail(f'{check.__name__}: the state has nothing to mutate: {exc!r}')
                self.assertNotEqual([], check(mutated), f'{check.__name__} passed a mutated state')

    def test_td04_smtp_mode(self):
        st = state('smtp')
        for kind in ACS_TYPES:
            self.assertEqual([], resources(st, kind), kind)
        self.assertEqual([], [r for r in resources(st, 'azapi_resource') if 'smtpUsernames' in r['values']['type']])
        self.assertEqual([], [r for r in resources(st, 'azurerm_role_assignment') if r['values'].get('role_definition_name') == 'Communication and Email Service Owner'])
        env = env_of(app(st, 'api'))
        expected = {'Email__Smtp__Host': 'smtp.example.invalid', 'Email__Smtp__Port': '2525', 'Email__Smtp__Username': 'demo-user',
                    'Email__Smtp__Sender': 'demo@example.invalid', 'Email__Smtp__EnableSsl': 'true'}
        self.assertEqual(expected, {k: env.get(k, {}).get('value') for k in expected})
        password = [s['values'] for s in resources(st, 'azurerm_key_vault_secret') if s['values']['name'] == 'smtp-password']
        self.assertEqual(['placeholder-not-a-secret'], [p.get('value') for p in password])
        # The rest of the profile does not depend on the e-mail mode.
        for check in CHECKS:
            if check is not check_email_acs:
                with self.subTest(check=check.__name__):
                    self.assertEqual([], check(st))

    def test_td05_no_secret_literals(self):
        files = [p for p in TF_DIR.rglob('*') if p.is_file() and '.terraform' not in p.parts and p.suffix in ('.tf', '.hcl', '.example', '.md')]
        files += [p for p in (ROOT / 'scripts/demo').glob('*') if p.is_file()]
        self.assertTrue(any(p.name == 'terraform.tfvars.example' for p in files), 'ARTIFACT_MISSING terraform.tfvars.example')
        for path in files:
            with self.subTest(path=str(path.relative_to(ROOT))):
                self.assertEqual([], check_no_secret_values(path.read_text()))
        self.assertNotEqual([], check_no_secret_values('mongodb+srv://admin:hunter2@cluster0.example.net'))
        self.assertNotEqual([], check_no_secret_values('"mongodb://resumiser-api:Zx81kQ@host/"'))
        self.assertEqual([], check_no_secret_values('format("mongodb+srv://%s:%s@%s/", u, p, h) "mongodb+srv://${u}:${p}@${h}"'))
        self.assertNotEqual([], check_no_secret_values('token ' + 'gh' + 'p_' + 'a' * 36))

    def test_td06_sensitive_variables_and_outputs(self):
        variables = hcl_blocks(read(f'{TF}/variables.tf'), 'variable')
        for name in ('smtp_password', 'anthropic_api_key'):
            self.assertRegex(variables.get(name, ''), r'(?m)^\s*sensitive\s*=\s*true', f'variable {name} is not sensitive')
        for name, body in hcl_blocks(read(f'{TF}/outputs.tf'), 'output').items():
            value = re.search(r'(?m)^\s*value\s*=\s*(.*)$', body)
            if value and re.search(r'password|secret|connection_string|primary_key|access_key|\.result\b|anthropic', value.group(1)):
                self.assertRegex(body, r'(?m)^\s*sensitive\s*=\s*true', f'output {name} exposes a secret')

    def test_td07_git_ignores_state_and_inputs(self):
        ignored = [f'{TF}/terraform.tfstate', f'{TF}/terraform.tfstate.backup', f'{TF}/.terraform/x', f'{TF}/terraform.tfvars',
                   f'{TF}/secrets.tfvars', f'{TF}/images.auto.tfvars.json', '.cache/terraform/plugins/x', f'{TF}/crash.log',
                   f'{TF}/.tftest-split/x.tftest.hcl', f'{TF}/backend.hcl', f'{TF}/terraform.tfvars.json']
        for path in ignored:
            with self.subTest(path=path):
                self.assertEqual(run('git', 'check-ignore', '-q', '--no-index', path).returncode, 0, f'{path} is not ignored')
        for path in (f'{TF}/terraform.tfvars.example', f'{TF}/.terraform.lock.hcl', f'{TF}/main.tf'):
            with self.subTest(path=path):
                self.assertEqual(run('git', 'check-ignore', '-q', '--no-index', path).returncode, 1, f'{path} is ignored')

    def test_td08_example_variables(self):
        example = read(f'{TF}/terraform.tfvars.example')
        variables = hcl_blocks(read(f'{TF}/variables.tf'), 'variable')
        required = {name for name, body in variables.items() if not re.search(r'(?m)^\s*default\s*=', body)}
        self.assertEqual({'subscription_id', 'prefix', 'github_owner', 'alert_email', 'atlas_org_id'}, required)
        assigned = set(re.findall(r'(?m)^([a-z_]+)\s*=', example))
        self.assertTrue(required <= assigned, f'missing {required - assigned}')
        self.assertFalse(assigned & {'smtp_password', 'anthropic_api_key', 'api_image', 'web_image'}, 'secrets and digests do not belong in the example')
        for name, value in re.findall(r'(?m)^([a-z_]+)\s*=\s*"([^"]*)"', example):
            with self.subTest(variable=name):
                self.assertRegex(value, r'^(<[^>]+>|00000000-0000-0000-0000-000000000000|[a-z]+|acs|EUROPE_WEST|swedencentral|germanywestcentral|you@example\.com)$')

    def test_td09_scripts_shellcheck_clean(self):
        scripts = [ROOT / 'scripts/demo' / s for s in SCRIPTS]
        for script in scripts:
            with self.subTest(script=script.name):
                text = script.read_text() if script.exists() else ''
                self.assertTrue(text.startswith('#!/usr/bin/env bash\n'), 'not a bash script')
                if script.name != 'lib.sh':
                    self.assertRegex(text, r'(?m)^set -euo pipefail$')
                self.assertNotRegex(text, r'(?m)^\s*set -[a-z]*x|set -o xtrace')
                # The README supports macOS, whose /bin/bash is 3.2: no Bash 4 syntax (DD-INF4-19 review R1).
                self.assertEqual([], re.findall(r'\$\{[A-Za-z_][A-Za-z0-9_]*(?:,,?|\^\^?)\}|\b(?:mapfile|readarray|declare -A|local -A)\b|&>>|\$\{[A-Za-z_][A-Za-z0-9_]*@[QEPAa]\}', text))
        modes = {line.split()[3]: line.split()[0] for line in run('git', 'ls-files', '-s', 'scripts/demo').stdout.splitlines()}
        for script in SCRIPTS:
            with self.subTest(executable=script):
                self.assertEqual(modes.get(f'scripts/demo/{script}'), '100755', 'not executable in git (INF-04 review R1)')
        result = run('docker', 'run', '--rm', '-v', f'{ROOT}:/work:ro', '-w', '/work', image_for('shellcheck'), '-x', '-P', 'SCRIPTDIR',
                     *[f'scripts/demo/{s}' for s in SCRIPTS], timeout=300)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)

    def test_td10_up_preflight_fails_loudly(self):
        cases = {
            'a missing tool': ({'missing': ('terraform',)}, {}, 'terraform is not installed'),
            'another subscription': ({}, {'STUB_SUBSCRIPTION': '99999999-9999-4999-8999-999999999999'}, 'az account set --subscription 00000000-0000-4000-8000-000000000000'),
            'not signed in': ({}, {'STUB_SUBSCRIPTION': ''}, 'az login'),
            'no Atlas key': ({}, {'MONGODB_ATLAS_PUBLIC_API_KEY': None, 'MONGODB_ATLAS_PRIVATE_API_KEY': None}, 'MONGODB_ATLAS_PUBLIC_API_KEY'),
            'no GHCR token': ({'missing': ('gh',)}, {'GHCR_TOKEN': None}, 'write:packages'),
        }
        for case, (world_args, env, message) in cases.items():
            with self.subTest(case=case):
                world = StubWorld(**world_args)
                try:
                    result, calls = world.run('up.sh', **env)
                finally:
                    world.close()
                self.assertNotEqual(result.returncode, 0)
                self.assertIn('preflight', result.stderr)
                self.assertIn(message, result.stderr)
                self.assertNotIn('docker build', calls)
                self.assertNotIn('stub-private-key-value', result.stdout + result.stderr)

    def test_td11_up_stops_on_a_private_package(self):
        world = StubWorld(replace_test=True)
        try:
            result, calls = world.run('up.sh', STUB_PUBLIC='0')
        finally:
            world.close()
        self.assertNotEqual(result.returncode, 0)
        out = result.stdout + result.stderr
        self.assertIn('docker push', calls)
        self.assertIn(f'https://github.com/users/{OWNER}/packages/container/package/resumiser-api', out)
        self.assertIn('Change visibility', out)
        self.assertNotIn(' apply', calls)
        for secret in ('stub-ghcr-token-value', 'anonymous-registry-token', 'stub-private-key-value'):
            self.assertNotIn(secret, out)

    def test_td12_up_applies_by_digest_then_waits_and_tests(self):
        world = StubWorld(replace_test=True)
        try:
            result, calls = world.run('up.sh', STUB_PUBLIC='1')
        finally:
            world.close()
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertIn('DOCKER_DEFAULT_PLATFORM', read('scripts/demo/up.sh'))
        self.assertIn(f'docker push ghcr.io/{OWNER}/resumiser-api:demo', calls.replace(' -q', ''))
        apply_at = calls.index(' apply')
        images = json.loads(calls[calls.index('{', apply_at):calls.index('}', apply_at) + 1])
        self.assertEqual(images, {'api_image': f'ghcr.io/{OWNER}/resumiser-api@sha256:' + 'a' * 64,
                                  'web_image': f'ghcr.io/{OWNER}/resumiser-web@sha256:' + 'b' * 64})
        self.assertLess(calls.index('docker build'), calls.index('docker push'))
        self.assertLess(calls.index('ghcr.io/v2/'), apply_at)
        waits = [line for line in calls.splitlines() if line.startswith('az resource show')]
        self.assertEqual(2, len(waits), calls)
        self.assertGreater(calls.index('az resource show'), apply_at)
        self.assertIn('test.sh https://public.example.invalid', calls)
        self.assertGreater(calls.index('test.sh'), calls.index('az resource show'))
        self.assertNotIn('stub-ghcr-token-value', result.stdout + result.stderr)

    def test_td13_test_waits_for_readiness_within_a_bound(self):
        server = http.server.ThreadingHTTPServer(('127.0.0.1', 0), Http503)
        thread = threading.Thread(target=server.serve_forever, daemon=True)
        thread.start()
        try:
            origin = f'http://127.0.0.1:{server.server_address[1]}'
            env = {k: v for k, v in os.environ.items() if not k.startswith('TF_VAR_')}
            env['DEMO_READY_TIMEOUT'] = '4'
            result = subprocess.run(['bash', str(ROOT / 'scripts/demo/test.sh'), origin], env=env, capture_output=True, text=True, timeout=60)
        finally:
            server.shutdown()
            server.server_close()
        self.assertNotEqual(result.returncode, 0)
        self.assertIn('within 4 s', result.stderr)
        self.assertNotIn('smoke:', result.stdout + result.stderr)

    def test_td14_down_asks_and_cleans_up(self):
        world = StubWorld()
        try:
            result, calls = world.run('down.sh', stdin='no\n')
            self.assertNotEqual(result.returncode, 0)
            self.assertIn('nothing was deleted', result.stdout + result.stderr)
            self.assertNotIn(' destroy', calls)

            world.log.write_text('')
            result, calls = world.run('down.sh', stdin='demo\n', STUB_DELETED_VAULTS='1')
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
            self.assertIn(' destroy', calls)
            # DD-INF4-19: a fresh runner has no images.auto.tfvars.json, and destroy still evaluates the apps, whose
            # image is required. down passes placeholder digests that the variables' own validation accepts.
            destroy = next(line for line in calls.splitlines() if ' destroy ' in f'{line} ')
            variables = read(f'{TF}/variables.tf')
            for name in ('api', 'web'):
                placeholder = re.search(rf'-var {name}_image=(\S+)', destroy)
                self.assertIsNotNone(placeholder, f'destroy without {name}_image: {destroy}')
                self.assertRegex(placeholder.group(1), rf'^ghcr\.io/{OWNER}/resumiser-{name}@sha256:0{{64}}$')
                self.assertIn(f'"^ghcr\\\\.io/${{lower(var.github_owner)}}/resumiser-{name}@sha256:[0-9a-f]{{64}}$"', variables)
            self.assertIn('az keyvault purge --name demo-vault', calls)
            self.assertIn('az group exists --name demo-demo', calls)
            self.assertNotIn('gh api', calls)

            world.log.write_text('')
            result, calls = world.run('down.sh', '--yes', STUB_GROUP_EXISTS='true')
            self.assertNotEqual(result.returncode, 0)
            self.assertIn('demo-demo still exists', result.stderr)

            world.log.write_text('')
            result, calls = world.run('down.sh', '--yes', '--delete-packages')
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
            self.assertNotIn('az keyvault purge', calls)
            for name in ('resumiser-api', 'resumiser-web'):
                self.assertIn(f'gh api --method DELETE /user/packages/container/{name}', calls)
        finally:
            world.close()

    def test_td15_readme_covers_the_owner_steps(self):
        readme = read(f'{TF}/README.md')
        for name in hcl_blocks(read(f'{TF}/variables.tf'), 'variable'):
            with self.subTest(variable=name):
                self.assertIn(f'`{name}`', readme)
        for command in ('scripts/demo/up.sh', 'scripts/demo/test.sh', 'scripts/demo/down.sh'):
            self.assertIn(command, readme)
        for heading in ('Prerequisites', 'Cost', 'Teardown', 'Troubleshooting'):
            self.assertRegex(readme, rf'(?m)^##+ .*{heading}')
        self.assertRegex(readme, r'(?i)state[^.]*secrets')
        self.assertIn('Change visibility', readme)
        self.assertIn('MONGODB_ATLAS_PUBLIC_API_KEY', readme)
        # INF-02: without its own VNet no load balancer or public IP is billed; the README says why it is gone.
        cost = re.search(r'(?ms)^## Cost\n(.*?)(?=^## )', readme).group(1)
        for phrase in ('0 to 1 USD', 'load balancer', 'public IP', 'VNet'):
            self.assertIn(phrase, cost)
        self.assertNotIn('about 26 USD', readme)
        self.assertRegex(readme, r'(?i)X-Forwarded-For')
        # INF-02 review R1: the stand is public, so the risk is anyone's, and test.sh checks the assumption it rests on.
        self.assertIn('anyone on the internet', cost)
        self.assertNotIn('A tester who forges', readme)
        self.assertIn('test.sh checks', cost)
        # INF-02 review D1: and that the API records the caller's public address, from its audit log.
        self.assertIn('audit log in Log Analytics', cost)
        self.assertIn('not your public address', readme)
        # INF-04: running from GitHub Actions, and where the state lives.
        actions = re.search(r'(?ms)^## GitHub Actions\n(.*?)(?=^## )', readme)
        self.assertIsNotNone(actions, 'no "## GitHub Actions" section')
        for phrase in ('scripts/demo/bootstrap.sh', '.github/workflows/demo.yml', 'Run workflow', 'Owner', 'Manage Actions access',
                       'access list', 'environment `demo`'):
            self.assertIn(phrase, actions.group(1))
        state_section = re.search(r'(?ms)^## State and secrets\n(.*?)(?=^## )', readme).group(1)
        for phrase in ('backend.hcl', 'Azure Blob', 'versioning'):
            self.assertIn(phrase, state_section)
        self.assertNotIn('on your machine. **The state holds', readme)

    def test_td21_region_follows_the_student_subscription(self):
        """INF-03: the default region is one the Azure for Students policy allows; only EU regions are accepted."""
        body = hcl_blocks(read(f'{TF}/variables.tf'), 'variable')['location']
        self.assertRegex(body, rf'(?m)^\s*default\s*=\s*"{DEMO_LOCATION}"')
        self.assertEqual(ALLOWED_LOCATIONS, set(re.findall(r'"([a-z]+)"', body.split('validation', 1)[1].split('error_message', 1)[0])))
        _, statuses, _, _, _ = terraform_tests()
        for run_name in ('inputs__location_default', 'inputs__location_germany', 'inputs__location_switzerland', 'inputs__location_other'):
            with self.subTest(run=run_name):
                self.assertEqual(statuses.get(run_name), 'pass')
        readme = read(f'{TF}/README.md')
        row = re.search(r'(?m)^\| `location` \|.*$', readme).group(0)
        for phrase in (f'`{DEMO_LOCATION}`', '`germanywestcentral`', 'Azure for Students'):
            self.assertIn(phrase, row)
        self.assertNotIn('All in **Germany West Central**', readme)

    # --- INF-04: GitHub Actions ------------------------------------------------------------------------------------

    def test_td22_workflow_is_a_thin_dispatch_wrapper(self):
        text = read(WORKFLOW)
        on = re.search(r'(?ms)^on:\n(.*?)^\S', text).group(1)
        self.assertEqual(['workflow_dispatch'], re.findall(r'(?m)^  ([A-Za-z_]+):', on))
        self.assertRegex(on, r'(?ms)command:.*type: choice.*options: \[up, test, down\]')
        self.assertIn('confirm:', on)
        permissions = dict(re.findall(r'(?m)^  ([a-z-]+):\s*(\S+)', re.search(r'(?ms)^permissions:\n(.*?)^\S', text).group(1)))
        self.assertEqual({'id-token': 'write', 'contents': 'read', 'packages': 'write'}, permissions)
        self.assertRegex(text, r'(?m)^    environment: demo$')
        self.assertRegex(text, r'(?ms)^concurrency:\n  group: demo\n  cancel-in-progress: false')
        for uses in re.findall(r'uses:\s*(\S+)', text):
            self.assertRegex(uses, r'^[\w.-]+/[\w.-]+@[0-9a-f]{40}$', f'unpinned {uses}')
        self.assertIn('persist-credentials: false', text)
        self.assertEqual(['bash scripts/demo/ci.sh'], [c.strip() for c in re.findall(r'run:\s*(.+)', text)])
        self.assertNotRegex(text, r'\$\{\{\s*(inputs|github\.event)[^}]*\}\}[^\n]*\n?\s*run:', 'an input expanded into a run line')
        # INF-04 review R1: the inputs hold the owner's e-mail, so they are a secret (masked); variables hold IDs only.
        self.assertEqual({'AZURE_CLIENT_ID', 'AZURE_TENANT_ID', 'AZURE_SUBSCRIPTION_ID', 'DEMO_BACKEND_HCL'}, set(re.findall(r'vars\.([A-Z_]+)', text)))
        self.assertIn('DEMO_TFVARS_JSON: ${{ secrets.DEMO_TFVARS_JSON }}', text)
        # Secrets reach the job only as environment variables of the script.
        for line in text.splitlines():
            if 'secrets.' in line:
                self.assertRegex(line, r'^      [A-Z][A-Za-z_]+: \$\{\{ secrets\.[A-Z_]+ \}\}$')
        image = image_for('actionlint')
        with tempfile.TemporaryDirectory() as tmp:
            os.chmod(tmp, 0o755)
            Path(tmp, 'demo.yml').write_text(text)
            lint = run('docker', 'run', '--rm', '-v', f'{tmp}:/work:ro', image, '/work/demo.yml', timeout=300)
            self.assertEqual(lint.returncode, 0, lint.stdout + lint.stderr)

    def test_td23_ci_dispatches_and_guards_down(self):
        tfvars = json.dumps({'subscription_id': '00000000-0000-4000-8000-000000000000', 'prefix': 'demo', 'github_owner': OWNER,
                             'alert_email': 'owner@example.invalid', 'smtp_username': 'mailer-user', 'smtp_sender': 'from@example.invalid'})
        backend = 'resource_group_name = "demo-tfstate"\nstorage_account_name = "demotfstate"\n'
        base = {'GITHUB_ACTIONS': 'true', 'DEMO_TFVARS_JSON': tfvars, 'DEMO_BACKEND_HCL': backend}
        cases = {
            'outside GitHub Actions': ({'GITHUB_ACTIONS': None, 'DEMO_COMMAND': 'up'}, 'inside GitHub Actions only', None),
            'no inputs': ({'DEMO_TFVARS_JSON': None, 'DEMO_COMMAND': 'up'}, 'bootstrap.sh', None),
            'unknown command': ({'DEMO_COMMAND': 'rm'}, "unknown command 'rm'", None),
            'down without confirm': ({'DEMO_COMMAND': 'down', 'DEMO_CONFIRM': ''}, 'nothing was deleted', None),
            'down with a wrong confirm': ({'DEMO_COMMAND': 'down', 'DEMO_CONFIRM': 'demo2'}, 'nothing was deleted', None),
            'down confirmed': ({'DEMO_COMMAND': 'down', 'DEMO_CONFIRM': 'demo'}, None, ' destroy'),
            'test': ({'DEMO_COMMAND': 'test'}, None, 'test.sh'),
            'up': ({'DEMO_COMMAND': 'up', 'STUB_PUBLIC': '1'}, None, ' apply'),
        }
        for case, (env, error, called) in cases.items():
            with self.subTest(case=case):
                world = StubWorld(replace_test=True, backend=False)
                try:
                    result, calls = world.run('ci.sh', **{**base, **env})
                    written = {name: (world.root / TF / name).read_text() if (world.root / TF / name).exists() else None
                               for name in ('terraform.tfvars.json', 'backend.hcl')}
                finally:
                    world.close()
                if error:
                    self.assertNotEqual(result.returncode, 0)
                    self.assertIn(error, result.stderr)
                    self.assertNotIn(' destroy', calls)
                    self.assertNotIn(' apply', calls)
                else:
                    self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
                    self.assertIn(called, calls)
                if 'GITHUB_ACTIONS' not in env and 'DEMO_TFVARS_JSON' not in env:
                    # INF-04 review R1: the runner hides these values in the public log from here on.
                    self.assertTrue(result.stdout.startswith('::add-mask::'), f'masking is not the first output: {result.stdout[:80]!r}')
                    for value in ('owner@example.invalid', 'mailer-user', 'from@example.invalid'):
                        self.assertIn(f'::add-mask::{value}\n', result.stdout)
                if not error:
                    self.assertEqual(json.loads(written['terraform.tfvars.json']), json.loads(tfvars))
                    self.assertEqual(written['backend.hcl'], backend)

    def test_td24_state_backend_and_ci_login(self):
        # Without backend.hcl the scripts stop before anything happens and name the bootstrap.
        world = StubWorld(backend=False)
        try:
            result, calls = world.run('up.sh')
        finally:
            world.close()
        self.assertNotEqual(result.returncode, 0)
        self.assertIn('preflight', result.stderr)
        self.assertIn('scripts/demo/bootstrap.sh', result.stderr)
        self.assertNotIn('docker build', calls)
        # On a workstation: the backend file, no OIDC, no service-principal login.
        world = StubWorld(replace_test=True)
        try:
            result, calls = world.run('up.sh', STUB_PUBLIC='1')
        finally:
            world.close()
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertRegex(calls, r'terraform -chdir=\S+ init .*-backend-config=backend\.hcl')
        self.assertIn('ARM_USE_OIDC= ', calls)
        self.assertNotIn('az login', calls)
        # In GitHub Actions: the job's OIDC token, then Terraform with ARM_USE_OIDC.
        oidc = {'ACTIONS_ID_TOKEN_REQUEST_URL': 'https://token.actions.example.invalid/x?v=1', 'ACTIONS_ID_TOKEN_REQUEST_TOKEN': 'runner-request-token',
                'AZURE_CLIENT_ID': CLIENT, 'AZURE_TENANT_ID': TENANT, 'AZURE_SUBSCRIPTION_ID': '00000000-0000-4000-8000-000000000000'}
        for script, args in (('up.sh', ()), ('down.sh', ('--yes',))):
            with self.subTest(script=script):
                world = StubWorld(replace_test=True)
                try:
                    result, calls = world.run(script, *args, STUB_PUBLIC='1', **oidc)
                finally:
                    world.close()
                self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
                self.assertIn('audience=api://AzureADTokenExchange', calls)
                self.assertIn(f'az login --service-principal -u {CLIENT} -t {TENANT} --federated-token github-oidc-jwt-stub', calls)
                self.assertIn(f'ARM_USE_OIDC=true ARM_CLIENT_ID={CLIENT}', calls)
                self.assertLess(calls.index('az login'), calls.index(' init '))
                for secret in ('github-oidc-jwt-stub', 'runner-request-token'):
                    self.assertNotIn(secret, result.stdout + result.stderr)
        failures = {'no client ID': ({'AZURE_CLIENT_ID': None}, 'AZURE_CLIENT_ID'),
                    'no OIDC token': ({'STUB_OIDC_EXIT': '22'}, 'id-token: write'),
                    # The owner's first run: Entra's reason must reach the log (it holds no token).
                    'the login fails': ({'STUB_LOGIN_EXIT': '1'}, 'AADSTS700213'),
                    # Review: whatever az prints, the token is redacted before it reaches the log.
                    'the login error repeats the token': ({'STUB_LOGIN_EXIT': '1', 'STUB_LOGIN_LEAK': '1'}, '--federated-token ***')}
        for case, (env, message) in failures.items():
            with self.subTest(case=case):
                world = StubWorld(replace_test=True)
                try:
                    result, calls = world.run('up.sh', STUB_PUBLIC='1', **{**oidc, **env})
                finally:
                    world.close()
                self.assertNotEqual(result.returncode, 0)
                self.assertIn('preflight', result.stderr)
                self.assertIn(message, result.stderr)
                self.assertNotIn(' init ', calls)
        # test.sh signs in again right before the audit-log query: a federated az login does not refresh (DD-INF4-06).
        text = read('scripts/demo/test.sh')
        self.assertGreaterEqual(text.count('ci_login'), 2)
        tail = text[text.rindex('ci_login'):]
        self.assertIn('observed_address_check', tail)
        self.assertNotIn('forwarded_header_probe', tail)

    def test_td25_bootstrap_sets_up_state_identity_and_github(self):
        secrets = {'MONGODB_ATLAS_PUBLIC_API_KEY': 'stub-public', 'MONGODB_ATLAS_PRIVATE_API_KEY': 'stub-private-key-value',
                   'TF_VAR_anthropic_api_key': 'sk-ant-stub-value'}
        secrets['STUB_INPUTS'] = json.dumps({'subscription_id': '00000000-0000-4000-8000-000000000000', 'prefix': 'demo', 'github_owner': OWNER,
                                             'location': DEMO_LOCATION, 'alert_email': 'owner@example.invalid'})
        world = StubWorld(backend=False)
        try:
            result, calls = world.run('bootstrap.sh')
            self.assertNotEqual(result.returncode, 0)
            self.assertIn('usage', result.stderr)

            world.log.write_text('')
            result, calls = world.run('bootstrap.sh', REPO, **secrets)
            out = result.stdout + result.stderr
            self.assertEqual(result.returncode, 0, out)
            stdin = Path(str(world.log) + '.stdin').read_text()
            backend = (world.root / TF / 'backend.hcl').read_text()

            owners_path = world.root / TF / 'owners.auto.tfvars.json'
            owners_file = json.loads(owners_path.read_text()) if owners_path.exists() else {}

            secrets['STUB_FEDERATED'] = json.dumps([{'name': 'github-demo', 'subject': f'repo:{REPO}:environment:demo'}])
            world.log.write_text('')
            again, calls_again = world.run('bootstrap.sh', REPO, STUB_EXISTING='1', **secrets)

            # The environment may deploy from main only: every other policy goes, also a tag named main (review R1).
            world.log.write_text('')
            policies, calls_policies = world.run('bootstrap.sh', REPO, STUB_EXISTING='1',
                                                 STUB_POLICIES='11 branch release/*\\n12 tag main\\n13 branch main\\n14 branch *\\n', **secrets)
            # An SMTP application created before the bootstrap (by the workstation) gets the workflow as an owner too.
            world.log.write_text('')
            smtp, calls_smtp = world.run('bootstrap.sh', REPO, STUB_EXISTING='1', STUB_SMTP_APP='1', **secrets)
            world.log.write_text('')
            smtp_owned, calls_smtp_owned = world.run('bootstrap.sh', REPO, STUB_EXISTING='1', STUB_SMTP_APP='1', STUB_SMTP_OWNED='1', **secrets)
            # The owner's first workflow run: this repository's OIDC tokens carry the immutable subject
            # (repo:<owner>@<id>/<repo>@<id>), so the credential must follow GitHub's own prefix, and an existing one is updated.
            immutable = {**secrets, 'STUB_OIDC_SUB': json.dumps({'use_default': True, 'use_immutable_subject': True,
                                                                 'sub_claim_prefix': 'repo:octo-owner@1001/resume-builder@2002'})}
            world.log.write_text('')
            moved, calls_moved = world.run('bootstrap.sh', REPO, STUB_EXISTING='1', **immutable)
            # A customised subject (other claims) cannot be predicted: stop before anything is created.
            world.log.write_text('')
            custom, calls_custom = world.run('bootstrap.sh', REPO, **{**secrets, 'STUB_OIDC_SUB': json.dumps({'use_default': False, 'include_claim_keys': ['repo', 'context']})})
            # Review D1: a failing lookup of the SMTP service principal stops the bootstrap instead of skipping it.
            world.log.write_text('')
            smtp_fail, _ = world.run('bootstrap.sh', REPO, STUB_EXISTING='1', STUB_SMTP_APP='1', STUB_SMTP_SP_EXIT='1', **secrets)
        finally:
            world.close()
        self.assertIn('BOOTSTRAP PASS', result.stdout)
        # Review R1: the inputs are read in a scratch folder, before any state exists; Terraform is initialised only on it.
        self.assertNotRegex(calls, r'-backend=false')
        self.assertNotRegex(calls, rf'terraform -chdir=\S*{TF} console')
        # A new subscription has Microsoft.Storage unregistered, and the Storage API then answers SubscriptionNotFound
        # (the owner's first bootstrap, 2026-12-04): register it, and wait, before the first storage call.
        self.assertIn('az provider register --namespace Microsoft.Storage --subscription 00000000-0000-4000-8000-000000000000 --wait', calls)
        self.assertLess(calls.index('az provider register --namespace Microsoft.Storage'), calls.index('az storage account create'))
        storage = next(line for line in calls.splitlines() if line.startswith('az storage account create'))
        for part in ('-n demotfstate', '-g demo-tfstate', f'-l {DEMO_LOCATION}', '--allow-blob-public-access false',
                     '--allow-shared-key-access false', '--min-tls-version TLS1_2'):
            self.assertIn(part, storage)
        self.assertIn('--enable-versioning true', calls)
        self.assertRegex(calls, r'az storage container create .*--auth-mode login')
        federated = next((line for line in calls.splitlines() if 'federated-credential create' in line), '')
        for part in (f'repo:{REPO}:environment:demo', 'https://token.actions.githubusercontent.com', 'api://AzureADTokenExchange'):
            self.assertIn(part, federated)
        self.assertRegex(calls, r'az role assignment create .*--role Owner .*--scope /subscriptions/00000000-0000-4000-8000-000000000000(\s|$)')
        self.assertEqual(2, len(re.findall(r'az role assignment create .*--role Storage Blob Data Contributor', calls)), 'the owner and the workflow')
        self.assertIn('admin-consent', calls)
        self.assertIn(f'gh api --method PUT repos/{REPO}/environments/demo', calls)
        self.assertRegex(calls, rf'gh api --method POST repos/{REPO}/environments/demo/deployment-branch-policies .*name=main')
        for name in ('AZURE_CLIENT_ID', 'AZURE_TENANT_ID', 'AZURE_SUBSCRIPTION_ID', 'DEMO_BACKEND_HCL'):
            self.assertRegex(calls, rf'gh variable set {name} --env demo --repo {REPO}')
        self.assertNotIn('gh variable set DEMO_TFVARS_JSON', calls, 'the inputs hold contact details: a secret (review R1)')
        self.assertIn('gh variable delete DEMO_TFVARS_JSON', calls, 'an earlier plain variable is removed')
        tfvars_sent = json.loads(re.search(r'(?m)^DEMO_TFVARS_JSON=(.*)$', stdin).group(1))
        self.assertEqual(sorted(tfvars_sent['entra_owner_ids']), sorted([ME, WORKFLOW_SP]))
        self.assertEqual(sorted(owners_file.get('entra_owner_ids', [])), sorted([ME, WORKFLOW_SP]), 'owners.auto.tfvars.json')
        # The trust boundary is in place before the identity that trusts it exists.
        self.assertLess(calls.index('environments/demo'), calls.index('federated-credential create'))
        for name in ('MONGODB_ATLAS_PUBLIC_API_KEY', 'MONGODB_ATLAS_PRIVATE_API_KEY', 'TF_VAR_ANTHROPIC_API_KEY', 'DEMO_TFVARS_JSON'):
            self.assertRegex(calls, rf'gh secret set {name} --env demo --repo {REPO}')
        self.assertNotIn('TF_VAR_SMTP_PASSWORD', calls, 'an unset secret is not stored')
        self.assertNotIn('owner@example.invalid', calls + out, 'the alert e-mail on a command line or in the output')
        self.assertIn('MONGODB_ATLAS_PRIVATE_API_KEY=stub-private-key-value', stdin)
        self.assertIn('TF_VAR_ANTHROPIC_API_KEY=sk-ant-stub-value', stdin)
        state_id = '/subscriptions/00000000-0000-4000-8000-000000000000/resourceGroups/demo-tfstate/providers/Microsoft.Storage/storageAccounts/demotfstate'
        creates = [line for line in calls.splitlines() if line.startswith('az role assignment create') and 'Storage Blob Data Contributor' in line]
        self.assertEqual(2, sum(f'--scope {state_id} ' in line for line in creates), 'the blob role is scoped to the state account')
        for name, secret in secrets.items():
            if name == 'STUB_INPUTS':
                continue
            self.assertNotIn(secret, calls, 'a secret on a command line')
            self.assertNotIn(secret, out)
        for key, value in (('resource_group_name', 'demo-tfstate'), ('storage_account_name', 'demotfstate'),
                           ('container_name', 'tfstate'), ('key', 'demo.tfstate')):
            self.assertRegex(backend, rf'(?m)^{key}\s*=\s*"{value}"$')
        self.assertEqual(again.returncode, 0, again.stdout + again.stderr)
        for created in ('ad app create', 'ad sp create', 'federated-credential create', 'role assignment create', 'ad app permission add'):
            self.assertNotIn(created, calls_again, f'{created} on a second run')
        self.assertEqual(policies.returncode, 0, policies.stdout + policies.stderr)
        for removed in ('11', '12', '14'):
            self.assertIn(f'gh api --method DELETE repos/{REPO}/environments/demo/deployment-branch-policies/{removed}', calls_policies)
        self.assertNotIn('deployment-branch-policies/13', calls_policies)
        self.assertNotIn('gh api --method POST', calls_policies)
        self.assertLess(calls_policies.rindex('deployment-branch-policies/'), calls_policies.index('az ad app list'), 'policies before the identity')
        self.assertEqual(smtp.returncode, 0, smtp.stdout + smtp.stderr)
        self.assertIn(f'az ad app owner add --id aaaaaaaa-0000-4000-8000-000000000001 --owner-object-id {WORKFLOW_SP}', calls_smtp)
        self.assertRegex(calls_smtp, r'az rest --method post --url https://graph\.microsoft\.com/v1\.0/servicePrincipals/aaaaaaaa-0000-4000-8000-000000000003/owners/\$ref')
        self.assertNotIn('ad app owner add', calls_smtp_owned)
        self.assertEqual(moved.returncode, 0, moved.stdout + moved.stderr)
        self.assertIn(f'gh api repos/{REPO}/actions/oidc/customization/sub', calls_moved)
        update = next((line for line in calls_moved.splitlines() if 'federated-credential update' in line), '')
        self.assertIn('--federated-credential-id github-demo', update)
        self.assertIn('"subject":"repo:octo-owner@1001/resume-builder@2002:environment:demo"', update)
        self.assertNotIn('federated-credential create', calls_moved)
        self.assertNotEqual(custom.returncode, 0)
        self.assertIn('OIDC subject', custom.stderr)
        self.assertNotIn('az group create', calls_custom)
        self.assertNotEqual(smtp_fail.returncode, 0)
        self.assertIn('service principal of demo-smtp', smtp_fail.stderr)
        self.assertNotIn('servicePrincipals/aaaaaaaa-0000-4000-8000-000000000003/owners/$ref', calls_smtp_owned)

    def test_td26_inputs_are_read_without_initialising_the_backend(self):
        """INF-04 review R1: bootstrap.sh reads the inputs before any state exists, with the backend block in place."""
        world = StubWorld(real_terraform=True, keep_backend_block=True)
        try:
            module = world.root / TF
            self.assertIn('backend "azurerm"', (module / 'versions.tf').read_text())
            (module / 'terraform.tfvars').write_text('subscription_id = "00000000-0000-4000-8000-000000000000"\nprefix = "demo"\n'
                                                     'github_owner = "octo-owner"\nalert_email = "owner@example.invalid"\n'
                                                     'atlas_org_id = "0123456789abcdef01234567"\n')
            (module / 'owners.auto.tfvars.json').write_text(json.dumps({'entra_owner_ids': [ME]}))
            env = {'PATH': str(world.bin), 'HOME': world.tmp.name, 'TF_PLUGIN_CACHE_DIR': str(PLUGINS), 'CHECKPOINT_DISABLE': '1'}
            # .terraform is shared with the working module, which may already be on the owner's remote state: what
            # matters is that reading the inputs leaves it as it was.
            marker = module / '.terraform' / 'terraform.tfstate'
            before = marker.read_bytes() if marker.exists() else None
            result = subprocess.run(['bash', '-c', 'source scripts/demo/lib.sh && read_inputs && printf "%s %s %s %s\\n%s\\n" '
                                     '"$SUBSCRIPTION_ID" "$PREFIX" "$OWNER" "$LOCATION" "$TFVARS_JSON"'],
                                    cwd=world.root, env=env, capture_output=True, text=True, timeout=120)
            after = marker.read_bytes() if marker.exists() else None
        finally:
            world.close()
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        first, second = result.stdout.splitlines()[:2]
        self.assertEqual(f'00000000-0000-4000-8000-000000000000 demo octo-owner {DEMO_LOCATION}', first)
        tfvars = json.loads(second)
        self.assertEqual(tfvars['alert_email'], 'owner@example.invalid')
        self.assertEqual(tfvars['entra_owner_ids'], [ME])
        self.assertNotIn('smtp_host', tfvars, 'unset inputs stay unset')
        self.assertEqual(before, after, 'reading the inputs changed the backend configuration')

    def test_td16_up_tells_an_unreachable_registry_from_a_private_package(self):
        cases = {'GHCR answers 503': {'STUB_MANIFEST_CODE': '503'}, 'the token request fails': {'STUB_TOKEN_CODE': '502'},
                 'no connection': {'STUB_CURL_EXIT': '28'}}
        for case, env in cases.items():
            with self.subTest(case=case):
                world = StubWorld(replace_test=True)
                try:
                    result, calls = world.run('up.sh', **env)
                finally:
                    world.close()
                self.assertNotEqual(result.returncode, 0)
                self.assertIn('could not ask ghcr.io', result.stderr)
                self.assertIn('try again', result.stderr)
                self.assertNotIn('Change visibility', result.stdout + result.stderr)
                self.assertNotIn(' apply', calls)

    def test_td17_input_errors_are_terraforms_own(self):
        """Real Terraform: missing inputs must not prompt, and a validation message must reach the owner."""
        inputs = {'TF_VAR_subscription_id': '00000000-0000-4000-8000-000000000000', 'TF_VAR_prefix': 'QA-1', 'TF_VAR_github_owner': OWNER,
                  'TF_VAR_alert_email': 'owner@example.invalid', 'TF_VAR_atlas_org_id': '0123456789abcdef01234567'}
        cases = {'no inputs': ({}, 'terraform.tfvars'), 'an invalid prefix': (inputs, 'prefix must be 3-11 lowercase letters')}
        for case, (env, message) in cases.items():
            for script in ('up.sh', 'down.sh'):
                with self.subTest(case=case, script=script):
                    world = StubWorld(real_terraform=True)
                    try:
                        result, calls = world.run(script, '--yes' if script == 'down.sh' else None, **env) if script == 'down.sh' else world.run(script, **env)
                    finally:
                        world.close()
                    self.assertNotEqual(result.returncode, 0)
                    self.assertIn('preflight', result.stderr)
                    self.assertIn(message, result.stderr)
                    self.assertNotIn('unexpected answer', result.stderr)
                    self.assertNotIn('docker build', calls)
                    self.assertNotIn('az ', calls)

    def test_td18_test_without_a_stand_fails_at_once(self):
        world = StubWorld()
        try:
            for case, args, env in (('no state', (), {'STUB_ORIGIN': ''}), ('not a URL', ('ftp://example.invalid',), {})):
                with self.subTest(case=case):
                    started = time.monotonic()
                    result, _ = world.run('test.sh', *args, DEMO_READY_TIMEOUT='60', **env)
                    self.assertNotEqual(result.returncode, 0)
                    self.assertLess(time.monotonic() - started, 20, 'test.sh waited for a stand that does not exist')
                    self.assertIn('scripts/demo/up.sh', result.stderr)
        finally:
            world.close()

    def test_td19_test_detects_a_forged_forwarded_address(self):
        """INF-02 review R1: trusting every address is safe only if the ingress appends the caller's real address."""
        text = read('scripts/demo/test.sh')
        self.assertIn('forwarded_header_probe', text)
        self.assertLess(text.index('scripts/release/smoke.sh'), text.index('forwarded_header_probe "$origin"'))
        modes = (('the ingress appends', False, None, None, True, ''), ('the ingress passes a forged address', True, None, None, False, 'honours a forged X-Forwarded-For'),
                 ('the API answers something else', False, 500, None, False, 'unexpected answer 500'),
                 ('a malformed trace ID', False, None, 'x") | union *', False, 'trace ID'),
                 ('no trace ID', False, None, '', False, 'trace ID'))
        for mode, key_on_header, status, trace, ok, message in modes:
            with self.subTest(mode=mode):
                FakeLogin.key_on_header, FakeLogin.status, FakeLogin.trace, FakeLogin.counts = key_on_header, status, trace, {}
                server = http.server.ThreadingHTTPServer(('127.0.0.1', 0), FakeLogin)
                threading.Thread(target=server.serve_forever, daemon=True).start()
                try:
                    origin = f'http://127.0.0.1:{server.server_address[1]}'
                    script = f'source {ROOT}/scripts/demo/lib.sh && forwarded_header_probe {origin} && echo "traces=${{#PROBE_TRACES[@]}} $(printf "%s\\n" "${{PROBE_TRACES[@]}}" | sort -u | wc -l)"'
                    result = subprocess.run(['bash', '-c', script], capture_output=True, text=True, timeout=120)
                finally:
                    server.shutdown()
                    server.server_close()
                    FakeLogin.status, FakeLogin.trace = None, None
                if ok:
                    self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
                    self.assertIn('forged X-Forwarded-For addresses are ignored', result.stdout)
                    self.assertRegex(result.stdout, r'traces=10 +10\b')  # one distinct trace per audited 401; the 11th login is limited
                else:
                    self.assertNotEqual(result.returncode, 0)
                    self.assertIn(message, result.stderr)
                    if key_on_header:
                        self.assertEqual(sum(FakeLogin.counts.values()), 25)
                    if trace is not None:
                        self.assertEqual(sum(FakeLogin.counts.values()), 1)  # it stops at the first unusable trace

    def test_td20_test_checks_the_address_the_api_records(self):
        """INF-02 review D1: a 429 does not show whose address the API sees. If the ingress replaced the header with its
        own address, every tester would share one limit. The API's audit log must show public, unforged addresses."""
        text = read('scripts/demo/test.sh')
        self.assertIn('observed_address_check', text)
        self.assertLess(text.index('forwarded_header_probe "$origin"'), text.index('observed_address_check'))
        self.assertIn('"${PROBE_TRACES[@]}"', text)
        public4, public6 = '93.184.216.34', '2a00:1450:4001:82a::200e'  # global unicast (IANA); never contacted
        traces = [f'00-{i:032x}-{i:016x}-00' for i in range(1, 11)]

        def lines(addresses, extra=()):
            """Log rows for the probe's traces, address by address, plus rows of other requests."""
            return json.dumps([[t, a] for t, a in zip(traces, addresses)] + [list(e) for e in extra])

        smoke = ('00-' + 'f' * 32 + '-' + 'f' * 16 + '-00', public4)
        cases = {
            'every probe line, public IPv4': ({'STUB_LOG_ROWS': lines([public4] * 10)}, True, ''),
            'every probe line, public IPv6': ({'STUB_LOG_ROWS': lines([public6] * 10)}, True, ''),
            'nine first, then all ten': ({'STUB_LOG_ROWS_1': lines([public4] * 9), 'STUB_LOG_ROWS': lines([public4] * 10)}, True, ''),
            # Review D3: the smoke line and nine public probe lines first; the late tenth is the ingress's address.
            'nine and the smoke line first, the late tenth internal': ({'STUB_LOG_ROWS_1': lines([public4] * 9, [smoke]),
                                                                        'STUB_LOG_ROWS': lines([public4] * 9 + ['100.100.12.7'], [smoke])},
                                                                       False, 'not your public address'),
            'other requests do not count': ({'STUB_LOG_ROWS': lines([public4] * 9, [smoke, ('00-' + 'e' * 32 + '-' + 'e' * 16 + '-00', public6)])},
                                            False, 'did not reach Log Analytics'),
            'no record before the timeout': ({'STUB_LOG_ROWS': '[]'}, False, 'did not reach Log Analytics'),
            'an internal address on another request': ({'STUB_LOG_ROWS': lines([public4] * 10, [('00-' + 'd' * 32 + '-' + 'd' * 16 + '-00', '10.0.0.4')])}, True, ''),
            'the ingress (carrier-grade NAT)': ({'STUB_LOG_ROWS': lines(['100.100.12.7'] * 10)}, False, 'not your public address'),
            'the ingress (10/8, IPv4-mapped)': ({'STUB_LOG_ROWS': lines(['::ffff:10.0.4.2'] * 10)}, False, 'not your public address'),
            'the ingress (IPv6 unique local)': ({'STUB_LOG_ROWS': lines(['fd00:1::4'] * 10)}, False, 'not your public address'),
            'a documentation IPv4 address': ({'STUB_LOG_ROWS': lines(['198.51.100.20'] * 10)}, False, 'not your public address'),
            'a documentation IPv6 address': ({'STUB_LOG_ROWS': lines(['2001:db8::5'] * 10)}, False, 'not your public address'),
            'a multicast address': ({'STUB_LOG_ROWS': lines(['224.0.0.5'] * 10)}, False, 'not your public address'),
            'a reserved address': ({'STUB_LOG_ROWS': lines(['240.0.0.1'] * 10)}, False, 'not your public address'),
            'not an address': ({'STUB_LOG_ROWS': lines(['unknown'] * 10)}, False, 'not your public address'),
            'a forged address': ({'STUB_LOG_ROWS': lines([public4] * 9 + ['203.0.113.7'])}, False, 'forged'),
            'a forged address, IPv4-mapped': ({'STUB_LOG_ROWS': lines([public4] * 9 + ['::FFFF:203.0.113.7'])}, False, 'forged'),
            'no probe login to look for': ({'TRACES': ''}, False, 'inconclusive'),
        }
        for case, (rows_env, ok, message) in cases.items():
            with self.subTest(case=case):
                world = StubWorld()
                try:
                    ids = rows_env.get('TRACES', ' '.join(traces))
                    script = (f'source {world.root}/scripts/demo/lib.sh && '
                              f'observed_address_check 11111111-2222-4333-8444-555555555555 2026-12-02T10:00:00Z {ids}')
                    env = {'PATH': str(world.bin), 'HOME': world.tmp.name, 'STUB_LOG': str(world.log),
                           'DEMO_LOG_TIMEOUT': '3', 'DEMO_LOG_POLL': '1', **rows_env}
                    result = subprocess.run(['bash', '-c', script], env=env, capture_output=True, text=True, timeout=60)
                    calls = world.log.read_text()
                finally:
                    world.close()
                if 'TRACES' in rows_env:  # inconclusive before any query
                    self.assertNotIn('loganalytics', calls)
                else:
                    self.assertIn('api.loganalytics.io/v1/workspaces/11111111-2222-4333-8444-555555555555/query', calls)
                    self.assertIn(traces[0], calls)  # the query names the probe's traces
                if ok:
                    self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
                    self.assertIn('the API records your public address', result.stdout)
                else:
                    self.assertNotEqual(result.returncode, 0, result.stdout)
                    self.assertIn(message, result.stderr)


if __name__ == '__main__':
    unittest.main()
