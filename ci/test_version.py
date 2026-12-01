import copy
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch

from package import (
    PRODUCT_INFO_URL,
    SOURCE_DIRECTORIES,
    SOURCE_ROOT_FILES,
    UPDATE_SOURCE_URL,
    is_forbidden_source_path,
    write_update_metadata,
)
from version import bump, classify, code_changed, commit_level


class VersionTests(unittest.TestCase):
    def setUp(self):
        self.old = {
            'schema': 1,
            'compatibility': {'font-type': 'Int32'},
            'features': {'low-hp-banner': 'HEAL Alice  42%'},
        }
        self.new = copy.deepcopy(self.old)

    def test_unchanged_patch(self):
        self.assertEqual(classify(self.old, self.new)[0], 'patch')

    def test_breaking_contract_major(self):
        self.new['compatibility']['font-type'] = 'String'
        self.assertEqual(classify(self.old, self.new)[0], 'major')

    def test_removed_feature_major(self):
        del self.new['features']['low-hp-banner']
        self.assertEqual(classify(self.old, self.new)[0], 'major')

    def test_added_feature_minor(self):
        self.new['features']['sound'] = True
        self.assertEqual(classify(self.old, self.new)[0], 'minor')

    def test_changed_feature_minor(self):
        self.new['features']['low-hp-banner'] = 'CRITICAL Alice  42%'
        self.assertEqual(classify(self.old, self.new)[0], 'minor')

    def test_added_compatible_field_minor(self):
        self.new['compatibility']['position-type'] = 'Double'
        self.assertEqual(classify(self.old, self.new)[0], 'minor')

    def test_major_wins(self):
        self.new['features']['new'] = 1
        self.new['compatibility']['font-type'] = 'String'
        self.assertEqual(classify(self.old, self.new)[0], 'major')

    def test_schema_change_rejected(self):
        self.new['schema'] = 2
        with self.assertRaises(ValueError):
            classify(self.old, self.new)

    def test_versions(self):
        self.assertEqual(bump('v1.2.3', 'major'), '2.0.0')
        self.assertEqual(bump('v1.2.3', 'minor'), '1.3.0')
        self.assertEqual(bump('v1.2.3', 'patch'), '1.2.4')

    def test_commit_declarations(self):
        for msg in ['feat!: remove field', 'fix(config)!: migration', 'fix: x\n\nBREAKING CHANGE: y']:
            self.assertEqual(commit_level(msg), 'major')
        self.assertEqual(commit_level('feat(hud): add mode'), 'minor')
        self.assertEqual(commit_level('fix: color'), 'patch')


class GitWorkflowTests(unittest.TestCase):
    def test_release_sequence_and_rerun(self):
        script = Path(__file__).with_name('version.py').resolve()
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)

            def git(*args):
                return subprocess.check_output(['git', *args], cwd=root, text=True).strip()

            git('init', '-q')
            git('config', 'user.name', 'Version test')
            git('config', 'user.email', 'test@example.invalid')
            (root / 'dist').mkdir()
            current = {
                'schema': 1,
                'compatibility': {'schema.field': 'Int32'},
                'features': {'banner': 'yes'},
            }

            def calculate(base=''):
                (root / 'dist/contracts.json').write_text(json.dumps(current))
                output = root / 'github-output'
                output.write_text('')
                env = dict(os.environ, GITHUB_OUTPUT=str(output))
                subprocess.run(
                    [sys.executable, str(script), *(['--base', base] if base else [])],
                    cwd=root,
                    env=env,
                    check=True,
                    capture_output=True,
                )
                result = json.loads((root / 'dist/version.json').read_text())
                self.assertIn(f'publish={str(result["publish"]).lower()}', output.read_text().splitlines())
                return result['version']

            def commit(message, code=True):
                if code:
                    (root / 'src').mkdir(exist_ok=True)
                    with (root / 'src/HealersHelperPlugin.cs').open('a') as source:
                        source.write('// ' + message + '\n')
                    git('add', 'src/HealersHelperPlugin.cs')
                git('commit', '--allow-empty', '-qm', message)

            def baseline(tag):
                git('tag', tag)
                (root / 'dist/previous-contracts.json').write_text(json.dumps(current))

            commit('initial')
            self.assertEqual(calculate(), '1.0.0')
            baseline('v1.0.0')
            self.assertEqual(calculate('v1.0.0'), '1.0.0')
            self.assertTrue(json.loads((root / 'dist/version.json').read_text())['publish'])
            (root / 'README.md').write_text('Documentation only')
            git('add', 'README.md')
            commit('feat!: rewrite documentation', code=False)
            self.assertEqual(calculate('v1.0.0'), '1.0.0')
            self.assertFalse(json.loads((root / 'dist/version.json').read_text())['publish'])
            commit('fix: colors')
            self.assertEqual(calculate('v1.0.0'), '1.0.1')
            self.assertTrue(json.loads((root / 'dist/version.json').read_text())['publish'])
            baseline('v1.0.1')
            current['features']['new-mode'] = 'enabled'
            commit('new mode')
            self.assertEqual(calculate('v1.0.1'), '1.1.0')
            baseline('v1.1.0')
            current['compatibility']['schema.field'] = 'String'
            commit('schema migration')
            self.assertEqual(calculate('v1.1.0'), '2.0.0')


class CodeReleaseTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name)
        self.git('init', '-q')
        self.git('config', 'user.name', 'Release policy test')
        self.git('config', 'user.email', 'test@example.invalid')
        self.write('src/HealersHelperPlugin.cs', 'class Plugin {}')
        self.commit('initial')
        self.git('tag', 'v1.0.0')
        git_patch = patch('version.git', side_effect=self.git)
        git_patch.start()
        self.addCleanup(git_patch.stop)

    def git(self, *args):
        return subprocess.check_output(['git', *args], cwd=self.root, text=True).strip()

    def write(self, path, text):
        destination = self.root / path
        destination.parent.mkdir(parents=True, exist_ok=True)
        destination.write_text(text)

    def commit(self, message):
        self.git('add', '-A')
        self.git('commit', '-qm', message)

    def test_non_plugin_changes_do_not_release(self):
        for path in (
            'README.md',
            'docs/guide.md',
            'tests/Test.cs',
            'ci/version.py',
            '.github/workflows/build.yml',
            'src/HealersHelper.csproj',
            'src/VoK.HealersHelper.metadata',
            'src-dh5/HealersHelper.Dh5.csproj',
        ):
            self.write(path, 'changed')
        self.commit('feat!: non-plugin changes')
        self.assertFalse(code_changed('v1.0.0'))

    def test_edit_followed_by_docs_still_releases(self):
        self.write('src/HealersHelperPlugin.cs', 'class Plugin { int value; }')
        self.commit('fix: code')
        self.write('README.md', 'later docs')
        self.commit('docs: update')
        self.assertTrue(code_changed('v1.0.0'))

    def test_new_nested_source_releases(self):
        self.write('src/Nested/New.cs', 'class New {}')
        self.commit('feat: new code')
        self.assertTrue(code_changed('v1.0.0'))

    def test_dh5_source_changes_trigger_release(self):
        self.write('src-dh5/Dh5Plugin.cs', 'class Dh5Plugin {}')
        self.commit('feat: dh5 plugin')
        self.assertTrue(code_changed('v1.0.0'))

    def test_deleted_source_releases(self):
        self.git('rm', 'src/HealersHelperPlugin.cs')
        self.commit('remove code')
        self.assertTrue(code_changed('v1.0.0'))

    def test_renamed_source_releases(self):
        self.git('mv', 'src/HealersHelperPlugin.cs', 'src/Renamed.cs')
        self.commit('rename code')
        self.assertTrue(code_changed('v1.0.0'))

    def test_reverted_source_does_not_release(self):
        self.write('src/HealersHelperPlugin.cs', 'class Plugin { int value; }')
        self.commit('fix: code')
        self.git('revert', '--no-edit', 'HEAD')
        self.assertFalse(code_changed('v1.0.0'))

    def test_first_release_requires_source(self):
        self.assertTrue(code_changed(''))
        self.git('rm', 'src/HealersHelperPlugin.cs')
        self.write('README.md', 'docs only')
        self.commit('remove code')
        self.assertFalse(code_changed(''))

    def test_publisher_skips_build_only_before_using_git_or_github(self):
        self.write('dist/version.json', json.dumps({'publish': False}))
        script = Path(__file__).with_name('release.py').resolve()
        environment = dict(os.environ, PATH='')
        result = subprocess.run(
            [sys.executable, str(script)],
            cwd=self.root,
            env=environment,
            check=True,
            capture_output=True,
            text=True,
        )
        self.assertIn('Build only', result.stdout)

    def test_package_allowlist_covers_tracked_repository_files(self):
        repo_root = Path(__file__).resolve().parent.parent
        if not (repo_root / '.git').exists():
            return
        tracked = set(
            subprocess.check_output(['git', 'ls-files'], cwd=repo_root, text=True).splitlines()
        )
        packaged = set()
        for directory in SOURCE_DIRECTORIES:
            for path in (repo_root / directory).rglob('*'):
                rel = path.relative_to(repo_root)
                if path.is_file() and not is_forbidden_source_path(rel):
                    packaged.add(rel.as_posix())
        for name in SOURCE_ROOT_FILES:
            if (repo_root / name).is_file():
                packaged.add(name)
        self.assertTrue(tracked.issubset(packaged), f'Tracked files missing from package.py allowlist: {sorted(tracked - packaged)}')

    def test_no_private_keys_or_pfx_tracked_or_packaged(self):
        repo_root = Path(__file__).resolve().parent.parent
        if not (repo_root / '.git').exists():
            return
        tracked = subprocess.check_output(['git', 'ls-files'], cwd=repo_root, text=True).splitlines()
        for rel_str in tracked:
            rel = Path(rel_str)
            self.assertNotIn(rel.suffix.lower(), {'.key', '.pfx'}, f'Secret file tracked in git: {rel_str}')
            self.assertFalse(rel.name.lower().startswith('signing.'), f'Signing secret tracked in git: {rel_str}')
        for directory in SOURCE_DIRECTORIES:
            for path in (repo_root / directory).rglob('*'):
                if not path.is_file():
                    continue
                rel = path.relative_to(repo_root)
                if is_forbidden_source_path(rel):
                    continue
                self.assertNotIn(rel.suffix.lower(), {'.key', '.pfx'}, f'Secret file would be packaged: {rel}')
                if path.suffix.lower() in {'.pem', '.txt', '.json', '.md', '.py', '.cs'}:
                    raw = path.read_bytes()
                    pem_markers = (
                        b'-----BEGIN ' + b'PRIVATE KEY-----',
                        b'-----BEGIN RSA ' + b'PRIVATE KEY-----',
                        b'-----BEGIN ENCRYPTED ' + b'PRIVATE KEY-----',
                    )
                    for marker in pem_markers:
                        self.assertNotIn(marker, raw, f'Private PEM marker found in {rel}')

        # Also assert package.py explicitly filters .key / .pfx / signing.* even if present locally.
        for bad in (Path('ci/author.key'), Path('ci/author.pfx'), Path('src-dh5/signing.pfx'), Path('.sdk-cache/dh5/VoK.Sdk.dll')):
            self.assertTrue(is_forbidden_source_path(bad), f'is_forbidden_source_path must reject {bad}')

    def test_readme_documents_all_settings_hotkeys_and_gamification(self):
        repo_root = Path(__file__).resolve().parent.parent
        if not (repo_root / '.git').exists():
            return
        settings_src = (repo_root / 'src/Settings.cs').read_text(encoding='utf-8')
        settings_class_src = settings_src.split('internal sealed class SettingsStore', 1)[0]
        stats_src = (repo_root / 'src/HealerStats.cs').read_text(encoding='utf-8')
        readme = (repo_root / 'README.md').read_text(encoding='utf-8')

        properties = re.findall(
            r'\bpublic\s+(?!static\b|const\b|void\b|Settings\b)[\w<>?.\[\]]+\s+(\w+)\s*\{\s*get;\s*set;\s*\}',
            settings_class_src,
        )
        self.assertGreaterEqual(len(properties), 55, 'Expected >= 55 public Settings properties')
        missing_props = [prop for prop in properties if prop not in readme]
        self.assertEqual(missing_props, [], f'Settings properties missing from README.md: {missing_props}')

        ranks = re.findall(r'=>\s*"([^"]+)"', stats_src.split('RankForSaves', 1)[1].split(';', 1)[0])
        self.assertEqual(len(ranks), 8, f'Expected 8 prestige ranks, got {ranks}')
        missing_ranks = [rank for rank in ranks if rank not in readme]
        self.assertEqual(missing_ranks, [], f'Prestige ranks missing from README.md: {missing_ranks}')

        self.assertIn('### Gamification options explainer', readme)
        self.assertIn('## Release history', readme)

    def test_write_update_metadata_emits_valid_dh5_feed(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            fake_zip = root / 'HealersHelper-1.6.1-dh5-plugin.zip'
            payload_bytes = b'dh5-plugin-zip-test-payload'
            fake_zip.write_bytes(payload_bytes)
            expected_sha512 = hashlib.sha512(payload_bytes).hexdigest().upper()
            out_path = root / 'dist' / 'plugin.metadata'

            returned = write_update_metadata(fake_zip, '1.6.1', output_path=out_path)
            self.assertEqual(returned, out_path)
            data = json.loads(out_path.read_text(encoding='utf-8'))

            self.assertEqual(data['PluginName'], 'Healers Helper')
            self.assertEqual(data['ProductInfoUrl'], PRODUCT_INFO_URL)
            self.assertEqual(data['UpdateSource'], UPDATE_SOURCE_URL)
            self.assertEqual(data['CurrentVersion'], '1.6.1.0')
            self.assertEqual(data['Sequence'], 0)
            self.assertIsNone(data['MinimumVersion'])
            self.assertEqual(len(data['AllowedVersions']), 1)
            entry = data['AllowedVersions'][0]
            self.assertEqual(entry['Version'], '1.6.1.0')
            self.assertEqual(
                entry['Url'],
                'https://github.com/Hagaygur/DDO-Healers-Helper/releases/download/v1.6.1/HealersHelper-1.6.1-dh5-plugin.zip',
            )
            self.assertEqual(entry['Checksum'], expected_sha512)
            self.assertEqual(len(entry['Checksum']), 128)
            self.assertRegex(entry['Checksum'], r'^[0-9A-F]{128}$')


if __name__ == '__main__':
    unittest.main()
