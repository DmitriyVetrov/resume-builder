"""P15 AC-P15-01 (IMG01) and AC-P15-06 (PL01-PL03): the API image recipe, the deploy workflow and the release scripts."""
import json
import os
import re
import tempfile
import unittest
from pathlib import Path

from infra_helpers import ROOT, images_lock, read, run

SECRET_NAME = re.compile(r'(PASSWORD|SECRET|TOKEN|APIKEY|API_KEY|CONNECTIONSTRING|CONNECTION_STRING|ACCOUNTKEY)', re.I)
DEPLOY_VARIABLES = ('AZURE_CLIENT_ID', 'AZURE_TENANT_ID', 'AZURE_SUBSCRIPTION_ID', 'RESOURCE_GROUP', 'ACR_NAME', 'PUBLIC_ORIGIN', 'DEPLOY_PARAMETERS')
DIGEST = 'sha256:' + 'a' * 64


def dockerfile_problems(text, lock):
    problems = []
    lines = [l.strip() for l in text.replace('\\\n', ' ').splitlines() if l.strip() and not l.strip().startswith('#')]
    stages, froms = set(), []
    for line in lines:
        match = re.match(r'FROM\s+(?:--platform=\S+\s+)?(\S+)(?:\s+AS\s+(\S+))?$', line, re.I)
        if match:
            image, alias = match.groups()
            froms.append(image)
            if image not in stages and image not in (lock.get('DOTNET_SDK'), lock.get('ASPNET_RUNTIME')):
                problems.append(f'FROM {image} is not a pinned image from images.lock')
            if alias:
                stages.add(alias)
    if not froms or froms[-1] != lock.get('ASPNET_RUNTIME'):
        problems.append('the final stage is not the pinned ASP.NET runtime')
    final = lines[max(i for i, l in enumerate(lines) if l.upper().startswith('FROM')):] if froms else []
    users = [l.split(None, 1)[1] for l in final if l.upper().startswith('USER ')]
    if not users or users[-1] in ('root', '0', '0:0', 'root:root'):
        problems.append(f'final stage user {users}')
    if not any('dotnet restore' in l and '--locked-mode' in l for l in lines):
        problems.append('restore is not --locked-mode')
    for line in lines:
        match = re.match(r'(ENV|ARG)\s+(\S+?)(?:[= ]\s*(\S.*))?$', line, re.I)
        if match and SECRET_NAME.search(match.group(2)) and match.group(3):
            problems.append(f'{match.group(1)} {match.group(2)} carries a value')
    if 'ENTRYPOINT ["dotnet", "ResumeBuilder.Api.dll"]' not in lines:
        problems.append('entrypoint is not ["dotnet", "ResumeBuilder.Api.dll"]')
    return problems


def top_level_block(text, key):
    match = re.search(rf'^{key}:\s*\n((?:[ \t]+.*\n|\s*\n)*)', text, re.M)
    return match.group(1) if match else None


def workflow_problems(text):
    problems = []
    on = top_level_block(text, 'on')
    triggers = re.findall(r'^  ([A-Za-z_]+):', on or '', re.M)
    if triggers != ['workflow_dispatch']:
        problems.append(f'triggers {triggers}')
    permissions = dict(re.findall(r'^  ([a-z-]+):\s*(\S+)', top_level_block(text, 'permissions') or '', re.M))
    if permissions != {'id-token': 'write', 'contents': 'read'}:
        problems.append(f'permissions {permissions}')
    if not re.search(r'^    environment:\s*production\s*$', text, re.M):
        problems.append('no production environment')
    for uses in re.findall(r'uses:\s*(\S+)', text):
        if not re.fullmatch(r'[\w.-]+/[\w.-]+@[0-9a-f]{40}', uses):
            problems.append(f'unpinned {uses}')
    if 'persist-credentials: false' not in text:
        problems.append('checkout keeps credentials')
    for command in re.findall(r'run:\s*(.+)', text):
        if not re.fullmatch(r'bash scripts/release/[a-z-]+\.sh(\s.*)?', command.strip()):
            problems.append(f'run step {command.strip()!r} is not a release script')
    for secret in re.findall(r'secrets\.(\w+)', text):
        problems.append(f'secret {secret}')
    return problems


def stub_path(tmp):
    """`az`, `docker`, `git` and `curl` stubs that record every call, so a refusal provably happens first."""
    bin_dir = Path(tmp, 'bin')
    bin_dir.mkdir()
    log = Path(tmp, 'calls.log')
    for tool in ('az', 'docker', 'curl', 'jq'):
        path = bin_dir / tool
        path.write_text(f'#!/usr/bin/env bash\necho "{tool} $*" >> "{log}"\nexit 0\n')
        path.chmod(0o755)
    return bin_dir, log


class ReleasePolicyTests(unittest.TestCase):
    def test_img01_the_api_dockerfile_is_pinned_non_root_and_secret_free(self):
        lock = images_lock()
        self.assertIn('DOTNET_SDK', lock)
        self.assertIn('ASPNET_RUNTIME', lock)
        self.assertRegex(lock['DOTNET_SDK'], r'^mcr\.microsoft\.com/dotnet/sdk:10\.0\.3\d+-noble@')
        self.assertRegex(lock['ASPNET_RUNTIME'], r'^mcr\.microsoft\.com/dotnet/aspnet:10\.0\.\d+-noble-chiseled-extra@')
        self.assertEqual([], dockerfile_problems(read('backend/Dockerfile'), lock))
        ignored = read('backend/.dockerignore').split()
        for entry in ('**/bin', '**/obj', 'tests'):
            self.assertIn(entry, ignored)

    def test_img01_negative_mutations(self):
        lock = images_lock()
        base = read('backend/Dockerfile')
        mutations = {
            'tag only': base.replace(lock['ASPNET_RUNTIME'], lock['ASPNET_RUNTIME'].split('@')[0]),
            'root user': re.sub(r'^USER .*$', 'USER root', base, flags=re.M),
            'secret env': base.replace('ENTRYPOINT', 'ENV Mongo__ConnectionString=mongodb://u:p@h\nENTRYPOINT', 1),
            'floating restore': base.replace('--locked-mode', ''),
        }
        for label, mutated in mutations.items():
            with self.subTest(label=label):
                self.assertNotEqual(mutated, base)
                self.assertNotEqual([], dockerfile_problems(mutated, lock))

    def test_pl01_the_deploy_workflow_is_manual_oidc_and_script_only(self):
        self.assertEqual([], workflow_problems(read('.github/workflows/deploy.yml')))

    def test_pl01_negative_mutations(self):
        base = read('.github/workflows/deploy.yml')
        sha = re.search(r'@([0-9a-f]{40})', base).group(1)
        mutations = {
            'push trigger': base.replace('  workflow_dispatch:', '  push:\n    branches: [main]\n  workflow_dispatch:', 1),
            'write contents': base.replace('contents: read', 'contents: write', 1),
            'tag pinned': base.replace('@' + sha, '@v4', 1),
            'inline command': base.replace('bash scripts/release/deploy.sh', 'az deployment group create', 1),
            'cloud secret': base.replace('bash scripts/release/deploy.sh', 'bash scripts/release/deploy.sh ${{ secrets.AZURE_PASSWORD }}', 1),
            'no environment': re.sub(r'^    environment:.*\n', '', base, flags=re.M),
        }
        for label, mutated in mutations.items():
            with self.subTest(label=label):
                self.assertNotEqual(mutated, base)
                self.assertNotEqual([], workflow_problems(mutated))

    def test_pl02_deploy_refuses_to_start_without_each_required_variable(self):
        script = ROOT / 'scripts/release/deploy.sh'
        self.assertTrue(script.exists(), 'ARTIFACT_MISSING scripts/release/deploy.sh')
        with tempfile.TemporaryDirectory() as tmp:
            bin_dir, log = stub_path(tmp)
            complete = {name: f'value-{name.lower()}' for name in DEPLOY_VARIABLES}
            for missing in DEPLOY_VARIABLES:
                with self.subTest(missing=missing):
                    env = {'PATH': f'{bin_dir}:/usr/bin:/bin', 'HOME': tmp, **{k: v for k, v in complete.items() if k != missing}}
                    result = run('bash', str(script), env=env)
                    self.assertEqual(result.returncode, 2, result.stdout + result.stderr)
                    self.assertIn(missing, result.stderr)
                    self.assertFalse(log.exists() and log.read_text().strip(), f'called before refusing: {log.read_text() if log.exists() else ""}')

    def test_pl03_rollback_accepts_only_a_record_with_two_digests(self):
        script = ROOT / 'scripts/release/rollback.sh'
        self.assertTrue(script.exists(), 'ARTIFACT_MISSING scripts/release/rollback.sh')
        with tempfile.TemporaryDirectory() as tmp:
            calls = Path(tmp, 'deploy.args')
            deploy = Path(tmp, 'deploy-stub.sh')
            deploy.write_text(f'#!/usr/bin/env bash\necho "$*" > "{calls}"\n')
            deploy.chmod(0o755)
            api = f'example.azurecr.io/resumiser-api@{DIGEST}'
            web = f'example.azurecr.io/resumiser-web@{DIGEST}'
            env = {**os.environ, 'RELEASE_DEPLOY': str(deploy)}
            records = {
                'no web image': {'gitSha': 'a' * 40, 'apiImage': api},
                'no api image': {'gitSha': 'a' * 40, 'webImage': web},
                'tag, not digest': {'gitSha': 'a' * 40, 'apiImage': 'example.azurecr.io/resumiser-api:latest', 'webImage': web},
            }
            for label, record in records.items():
                with self.subTest(label=label):
                    path = Path(tmp, 'record.json')
                    path.write_text(json.dumps(record))
                    result = run('bash', str(script), str(path), env=env)
                    self.assertEqual(result.returncode, 2, result.stdout + result.stderr)
                    self.assertFalse(calls.exists(), 'deployed from an invalid record')
            path = Path(tmp, 'record.json')
            path.write_text(json.dumps({'gitSha': 'a' * 40, 'apiImage': api, 'webImage': web, 'deployedAt': '2026-11-22T12:00:00Z'}))
            result = run('bash', str(script), str(path), env=env)
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
            self.assertEqual(calls.read_text().split(), ['--images', api, web])


class FakeCloud:
    """Strict `az` and `docker` doubles that log every call (deltas 5 and 6). Any Azure command the release flow is not
    expected to use fails, so a reintroduced live-state read breaks the tests. `az deployment group create` notes whether
    the pending record was already published at that moment."""
    SHA = 'c' * 40
    API_DIGEST, WEB_DIGEST = 'sha256:' + 'e' * 64, 'sha256:' + 'f' * 64

    def __init__(self, tmp, registry='present', deploy_fails=False, smoke_passes=True, scan_passes=True, foreign_digest_first=False):
        self.tmp = Path(tmp)
        self.records = self.tmp / 'records'
        self.calls = self.tmp / 'calls'
        self.stdout_marker = self.tmp / 'smoke.ran'
        bin_dir = self.tmp / 'bin'; bin_dir.mkdir()
        acr_show = {'present': 'echo registry.azurecr.io', 'absent': 'echo "ResourceNotFound" >&2; exit 3',
                    'error': 'echo "AuthorizationFailed" >&2; exit 1'}[registry]
        (bin_dir / 'az').write_text(f"""#!/usr/bin/env bash
echo "az $*" >> "{self.calls}"
case "$1 $2 $3" in
  "account set "*|"login "*) exit 0 ;;
  "acr show "*) {acr_show} ;;
  "acr login "*) exit 0 ;;
  "acr repository show") [[ "$*" == *"resumiser-api:"* ]] && echo "{self.API_DIGEST}" || echo "{self.WEB_DIGEST}" ;;
  "deployment group create")
    if grep -q '^RELEASE RECORD BEGIN' "{self.tmp}/stdout" 2>/dev/null; then echo "az record-was-published" >> "{self.calls}"; fi
    exit {1 if deploy_fails else 0} ;;
  *) echo "unexpected az $*" >> "{self.calls}"; exit 9 ;;
esac
""")
        first = 'other.azurecr.io/resumiser-api@sha256:' + '9' * 64 if foreign_digest_first else ''
        (bin_dir / 'docker').write_text(f"""#!/usr/bin/env bash
echo "docker $*" >> "{self.calls}"
[[ "$1 $2" == "image inspect" ]] && echo "{first or 'registry.azurecr.io/resumiser-api@sha256:' + '9' * 64}"
exit 0
""")
        for tool in ('az', 'docker'):
            (bin_dir / tool).chmod(0o755)
        smoke = self.tmp / 'smoke.sh'
        smoke.write_text(f'#!/usr/bin/env bash\ntouch "{self.stdout_marker}"\nexit ' + ('0' if smoke_passes else '1') + '\n')
        smoke.chmod(0o755)
        scan = self.tmp / 'scan.sh'
        scan.write_text(f'#!/usr/bin/env bash\necho "scan $*" >> "{self.calls}"\nexit ' + ('0' if scan_passes else '1') + '\n')
        scan.chmod(0o755)
        self.summary = self.tmp / 'summary.md'
        self.env = {'PATH': f'{bin_dir}:/usr/bin:/bin', 'HOME': tmp, 'TMPDIR': tmp, 'RELEASE_RECORDS': str(self.records),
                    'GITHUB_STEP_SUMMARY': str(self.summary),
                    'RELEASE_SMOKE': str(smoke), 'RELEASE_SCAN': str(scan),
                    **{name: f'value-{name.lower()}' for name in DEPLOY_VARIABLES}}
        self.env['ACR_NAME'] = 'registry'

    def log(self):
        return self.calls.read_text() if self.calls.exists() else ''

    def deployments(self):
        return self.log().count('az deployment group create')

    def deploy(self, *args, **env):
        """Runs deploy.sh with stdout teed to a file the fake reads, as a job log would be."""
        out = self.tmp / 'stdout'
        script = f'bash {ROOT}/scripts/release/deploy.sh "$@" > >(tee "{out}") 2>&1'
        return run('bash', '-c', script, '_', *args, env={**self.env, **env}, timeout=120)

    def summary_record(self):
        """The pending record as an operator would copy it from the job summary."""
        text = self.summary.read_text()
        block = text.split('### Release record (pending)', 1)[1].split('```json', 1)[1].split('```', 1)[0]
        return json.loads(block)

    def stored(self):
        return [json.loads(p.read_text()) for p in self.records.glob('*.json')]

    def published_record(self, result):
        text = result.stdout
        if 'RELEASE RECORD BEGIN' not in text or 'RELEASE RECORD END' not in text:
            raise AssertionError('no release record was published in the job output')
        start, end = text.index('RELEASE RECORD BEGIN'), text.index('RELEASE RECORD END')
        return json.loads(text[start:end].split('\n', 1)[1])

    def rollback(self, record, raw=None, **env):
        path = self.tmp / 'record.json'
        path.write_text(raw if raw is not None else json.dumps(record))
        return run('bash', str(ROOT / 'scripts/release/rollback.sh'), str(path), env={**self.env, **env}, timeout=120)


API = f'registry.azurecr.io/resumiser-api@{DIGEST}'
WEB = f'registry.azurecr.io/resumiser-web@{DIGEST}'
GOOD = {'gitSha': 'a' * 40, 'apiImage': API, 'webImage': WEB}


class ReleaseFlowTests(unittest.TestCase):
    """PL04-PL11 (DD-P15-40, DD-P15-41): the release flow without live-state reads or automatic rollback."""

    def test_pl04_the_record_is_published_before_the_deployment_and_marked_after(self):
        with tempfile.TemporaryDirectory() as tmp:
            cloud = FakeCloud(tmp)
            result = cloud.deploy('--images', API, WEB, RELEASE_GIT_SHA=FakeCloud.SHA)
            self.assertEqual(result.returncode, 0, result.stdout)
            self.assertIn('az record-was-published', cloud.log())
            self.assertEqual(cloud.published_record(result), {**cloud.published_record(result), 'gitSha': FakeCloud.SHA, 'apiImage': API, 'webImage': WEB, 'status': 'pending'})
            [stored] = [json.loads(p.read_text()) for p in cloud.records.glob('*.json')]
            self.assertEqual(stored['status'], 'deployed')
            self.assertNotIn('unexpected az', cloud.log())
            self.assertIn('deployApps=true', cloud.log())
            self.assertNotIn('deployApps=false', cloud.log())

    def test_pl05_a_deployment_stopped_mid_way_is_repaired_from_the_published_record(self):
        with tempfile.TemporaryDirectory() as tmp:
            cloud = FakeCloud(tmp, deploy_fails=True)
            result = cloud.deploy('--images', API, WEB, RELEASE_GIT_SHA=FakeCloud.SHA)
            self.assertNotEqual(result.returncode, 0)
            self.assertEqual(cloud.deployments(), 1, 'it rolled back by itself')
            self.assertFalse(cloud.stdout_marker.exists(), 'smoke ran after a failed deployment')
            self.assertIn('apps may be on two releases', result.stdout)
            self.assertIn('bash scripts/release/rollback.sh', result.stdout)
            self.assertEqual(cloud.published_record(result), cloud.summary_record())
            published = cloud.summary_record()
            self.assertEqual([r['status'] for r in cloud.stored()], ['pending'])
        with tempfile.TemporaryDirectory() as fresh:  # another workspace, as after a hosted runner is gone
            cloud = FakeCloud(fresh)
            result = cloud.rollback(published)  # exactly what the job summary held
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
            self.assertRegex(cloud.log(), rf'deployApps=true apiImage={re.escape(API)} webImage={re.escape(WEB)} release={FakeCloud.SHA}')
            self.assertNotIn('docker build', cloud.log())
            self.assertNotIn('unexpected az', cloud.log())

    def test_pl05_a_failed_smoke_stops_with_the_rollback_command(self):
        with tempfile.TemporaryDirectory() as tmp:
            cloud = FakeCloud(tmp, smoke_passes=False)
            result = cloud.deploy('--images', API, WEB, RELEASE_GIT_SHA=FakeCloud.SHA)
            self.assertNotEqual(result.returncode, 0)
            self.assertEqual(cloud.deployments(), 1)
            self.assertIn('bash scripts/release/rollback.sh', result.stdout)
            self.assertEqual([r['status'] for r in cloud.stored()], ['pending'])
            self.assertNotIn('(deployed)', cloud.summary.read_text())

    def test_pl06_a_failure_before_the_deployment_says_the_apps_were_not_touched(self):
        with tempfile.TemporaryDirectory() as tmp:
            cloud = FakeCloud(tmp, scan_passes=False)
            result = cloud.deploy()
            self.assertNotEqual(result.returncode, 0)
            self.assertEqual(cloud.deployments(), 0)
            self.assertIn('the apps were not touched', result.stdout)
            self.assertNotIn('docker push', cloud.log())
        with tempfile.TemporaryDirectory() as tmp:
            cloud = FakeCloud(tmp)
            cloud.summary.mkdir()  # a directory: the summary cannot be written
            result = cloud.deploy('--images', API, WEB, RELEASE_GIT_SHA=FakeCloud.SHA)
            self.assertNotEqual(result.returncode, 0)
            self.assertEqual(cloud.deployments(), 0)
            self.assertIn('the apps were not touched', result.stdout)
        with tempfile.TemporaryDirectory() as tmp:
            cloud = FakeCloud(tmp)
            (Path(tmp) / 'bin' / 'az').write_text('#!/usr/bin/env bash\nexit 1\n')
            result = cloud.deploy('--images', API, WEB, RELEASE_GIT_SHA=FakeCloud.SHA)
            self.assertNotEqual(result.returncode, 0)
            self.assertIn('the apps were not touched', result.stdout)

    def test_pl07_invalid_records_and_references_are_refused_before_any_deployment(self):
        records = {
            'empty repository': {**GOOD, 'apiImage': '@sha256:' + 'a' * 64},
            'empty path component': {**GOOD, 'webImage': f'registry.example//web@{DIGEST}'},
            'no registry path': {**GOOD, 'webImage': f'web@{DIGEST}'},
            'underscore in the host': {**GOOD, 'webImage': f'bad_host.example:443/web@{DIGEST}'},
            'port 65536': {**GOOD, 'webImage': f'registry.example:65536/web@{DIGEST}'},
            'port 0': {**GOOD, 'webImage': f'registry.example:0/web@{DIGEST}'},
            'DNS label of 64 characters': {**GOOD, 'webImage': f'{"r" * 64}.example/web@{DIGEST}'},
            'tag': {**GOOD, 'webImage': 'registry.azurecr.io/resumiser-web:latest'},
            'local image id': {**GOOD, 'webImage': 'sha256:' + 'a' * 64},
            'no commit': {**GOOD, 'gitSha': 'running'},
            'not a string': {**GOOD, 'apiImage': ['x']},
        }
        for label, record in records.items():
            with self.subTest(record=label), tempfile.TemporaryDirectory() as tmp:
                cloud = FakeCloud(tmp)
                self.assertEqual(cloud.rollback(record, REHEARSAL='1').returncode, 2)
                self.assertEqual(cloud.deployments(), 0)
        with self.subTest(record='two objects in one file'), tempfile.TemporaryDirectory() as tmp:
            cloud = FakeCloud(tmp)
            raw = json.dumps({'gitSha': 'a' * 40, 'apiImage': API}) + '\n' + json.dumps({'webImage': WEB})
            self.assertEqual(cloud.rollback(None, raw=raw).returncode, 2)
            self.assertEqual(cloud.deployments(), 0)
        for label, web in {'local image id': 'sha256:' + 'a' * 64, 'underscore in the host': f'bad_host.example:443/web@{DIGEST}'}.items():
            with self.subTest(images=label), tempfile.TemporaryDirectory() as tmp:
                cloud = FakeCloud(tmp)
                self.assertEqual(cloud.deploy('--images', API, web, RELEASE_GIT_SHA=FakeCloud.SHA, REHEARSAL='1').returncode, 2)
                self.assertEqual(cloud.deployments(), 0)
        with self.subTest(images='no release commit'), tempfile.TemporaryDirectory() as tmp:
            cloud = FakeCloud(tmp)
            self.assertEqual(cloud.deploy('--images', API, WEB).returncode, 2)
            self.assertEqual(cloud.deployments(), 0)
        with self.subTest(record='longest valid label and port'), tempfile.TemporaryDirectory() as tmp:
            cloud = FakeCloud(tmp)
            self.assertEqual(cloud.rollback({**GOOD, 'webImage': f'{"r" * 63}.example:65535/web@{DIGEST}'}).returncode, 0)
        with self.subTest(record='local image id on the rehearsal deploy path'), tempfile.TemporaryDirectory() as tmp:
            stub = Path(tmp, 'deploy-stub.sh')
            stub.write_text('#!/usr/bin/env bash\nexit 0\n'); stub.chmod(0o755)
            cloud = FakeCloud(tmp)
            self.assertEqual(cloud.rollback({**GOOD, 'webImage': 'sha256:' + 'a' * 64}, REHEARSAL='1', RELEASE_DEPLOY=str(stub)).returncode, 0)

    def test_pl08_the_registry_must_exist_and_a_failed_lookup_stops_without_writes(self):
        for state, expected in (('absent', 'deploy.sh --infrastructure'), ('error', 'cannot read the registry')):
            with self.subTest(registry=state), tempfile.TemporaryDirectory() as tmp:
                cloud = FakeCloud(tmp, registry=state)
                result = cloud.deploy()
                self.assertNotEqual(result.returncode, 0)
                self.assertIn(expected, result.stdout)
                self.assertNotIn('acr create', cloud.log())
                self.assertNotIn('docker push', cloud.log())
                self.assertEqual(cloud.deployments(), 0)

    def test_pl08_infrastructure_first_deploys_the_template_without_the_apps(self):
        with tempfile.TemporaryDirectory() as tmp:
            cloud = FakeCloud(tmp)
            result = cloud.deploy('--infrastructure')
            self.assertEqual(result.returncode, 0, result.stdout)
            self.assertEqual(cloud.deployments(), 1)
            self.assertIn('deployApps=false', cloud.log())
            self.assertNotIn('docker', cloud.log())
            self.assertFalse(cloud.stdout_marker.exists())

    def test_pl09_a_build_records_the_pushed_repository_digest_and_its_own_commit(self):
        with tempfile.TemporaryDirectory() as tmp:
            cloud = FakeCloud(tmp, foreign_digest_first=True)
            result = cloud.deploy(RELEASE_GIT_SHA='f' * 40)
            self.assertEqual(result.returncode, 0, result.stdout)
            record = cloud.published_record(result)
            head = run('git', 'rev-parse', 'HEAD').stdout.strip()
            self.assertEqual(record['gitSha'], head)
            self.assertEqual(record['apiImage'], f'registry.azurecr.io/resumiser-api@{FakeCloud.API_DIGEST}')
            self.assertEqual(record['webImage'], f'registry.azurecr.io/resumiser-web@{FakeCloud.WEB_DIGEST}')
            log = cloud.log()
            self.assertLess(log.index('scan '), log.index('docker push'), 'pushed before the scan')
            self.assertIn('deployApps=true', log)

    def test_pl10_a_failed_final_record_write_is_not_a_success(self):
        with tempfile.TemporaryDirectory() as tmp:
            cloud = FakeCloud(tmp)
            smoke = Path(tmp, 'smoke.sh')
            smoke.write_text(f'#!/usr/bin/env bash\nchmod 555 "{cloud.records}"\nexit 0\n')
            result = cloud.deploy('--images', API, WEB, RELEASE_GIT_SHA=FakeCloud.SHA)
            os.chmod(cloud.records, 0o755)
            self.assertNotEqual(result.returncode, 0)
            self.assertNotIn('released', result.stdout.splitlines()[-1])

    def test_pl11_the_smoke_helper_and_the_smoke_never_print_response_data(self):
        with tempfile.TemporaryDirectory() as tmp:
            Path(tmp, 'body').write_text('{"email": "canary-person@example.invalid"}')
            script = f'TMPD={tmp}; source {ROOT}/scripts/release/lib.sh; expect_status 401 200 "login after deletion"'
            result = run('bash', '-c', script, env={**os.environ, 'ROOT': str(ROOT)})
            self.assertNotEqual(result.returncode, 0)
            self.assertIn('login after deletion', result.stderr)
            self.assertNotIn('canary-person', result.stdout + result.stderr)
        for label, issuer in {'another host': lambda o: 'https://canary-issuer.example', 'trailing newline': lambda o: o + '\n'}.items():
            with self.subTest(issuer=label):
                server = _MetadataServer(issuer)
                try:
                    origin = f'http://127.0.0.1:{server.port}'
                    result = run('bash', str(ROOT / 'scripts/release/smoke.sh'), origin, origin, timeout=60)
                finally:
                    server.close()
                self.assertNotEqual(result.returncode, 0)
                self.assertIn('OAuth issuer', result.stdout + result.stderr)
                self.assertNotIn('canary-issuer', result.stdout + result.stderr)


class _MetadataServer:
    """Enough of an origin for smoke.sh to reach its OAuth metadata check, with a wrong issuer as the canary."""

    def __init__(self, issuer):
        import http.server, threading
        server = self

        class Handler(http.server.BaseHTTPRequestHandler):
            def log_message(self, *args):
                pass

            def do_GET(self):
                if self.path == '/resumes':
                    self.send_response(308); self.send_header('Location', 'https://example.invalid/resumes'); self.end_headers(); return
                body, kind = b'{}', 'application/json'
                if self.path == '/':
                    body, kind = b'<div id="root"></div>', 'text/html'
                elif self.path == '/.well-known/oauth-authorization-server':
                    body = json.dumps({'issuer': issuer(f'http://127.0.0.1:{server.port}')}).encode()
                self.send_response(200)
                self.send_header('Content-Type', kind)
                self.send_header('Content-Security-Policy', "default-src 'self'; connect-src 'self'")
                self.send_header('Strict-Transport-Security', 'max-age=31536000; includeSubDomains')
                self.send_header('X-Frame-Options', 'DENY')
                self.end_headers()
                self.wfile.write(body)

        self.httpd = http.server.HTTPServer(('127.0.0.1', 0), Handler)
        self.port = self.httpd.server_address[1]
        threading.Thread(target=self.httpd.serve_forever, daemon=True).start()

    def close(self):
        self.httpd.shutdown()

if __name__ == '__main__':
    unittest.main()
