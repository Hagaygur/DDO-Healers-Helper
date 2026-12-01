"""Validate DH 4 + DH 5 plugin ZIPs, create separate source archive, and write SHA256SUMS.txt."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import subprocess
import tempfile
import zipfile

from sign_dh5 import find_openssl, resolve_key_bytes

FORBIDDEN_SECRET_SUFFIXES = {'.key', '.pfx'}
PRODUCT_INFO_URL = 'https://github.com/Hagaygur/DDO-Healers-Helper'
UPDATE_SOURCE_URL = f'{PRODUCT_INFO_URL}/releases/latest/download/plugin.metadata'
SOURCE_DIRECTORIES = ('src', 'src-dh5', 'tests', 'ci', '.github', '.vscode', 'docs')
SOURCE_ROOT_FILES = (
    'README.md', 'INSTALL.txt', 'GITHUB.md', 'AGENTS.md', 'LICENSE.txt',
    'build.ps1', '.gitignore', 'HealersHelper.sln', 'global.json',
    '.vsconfig', '.editorconfig', '.gitattributes',
)
DH5_SIGNED_ENTRIES = sorted([
    'Healers Helper.entitlement',
    'Healers Helper.entitlement.sig',
    'Healers Helper.manifest',
    'Healers Helper.manifest.sig',
    'Healers Helper.pem',
    'VoK.HealersHelper.deps.json',
    'VoK.HealersHelper.dll',
    'plugin.metadata',
])
DH5_UNSIGNED_ENTRIES = sorted([
    'VoK.HealersHelper.deps.json',
    'VoK.HealersHelper.dll',
    'plugin.metadata',
])


def is_forbidden_source_path(path):
    parts = set(path.parts)
    if parts & {'bin', 'obj', '__pycache__', '.sdk-cache', '.build', 'dist'}:
        return True
    name = path.name.lower()
    if name.startswith('signing.'):
        return True
    if path.suffix.lower() in {'.pyc', '.user', *FORBIDDEN_SECRET_SUFFIXES}:
        return True
    return False


def validate_dh4_zip(dh4_zip, version):
    expected = ['plugins/HealersHelper/VoK.HealersHelper.' + ext for ext in ('dll', 'deps.json', 'metadata')]
    with zipfile.ZipFile(dh4_zip) as archive:
        assert archive.namelist() == expected, 'DH 4 installer must contain exactly three runtime files, DLL first'
        assert archive.testzip() is None
        metadata = json.loads(archive.read(expected[2]).decode('utf-8-sig'))
        assert metadata['Version'] == version + '.0'


def validate_dh5_zip(dh5_zip, version, require_signed):
    with zipfile.ZipFile(dh5_zip) as archive:
        names = archive.namelist()
        assert archive.testzip() is None
        for name in names:
            assert '\\' not in name and not name.startswith('./') and not name.startswith('/'), f'Non-canonical DH 5 entry: {name}'
            assert '/' not in name, f'DH 5 entry must sit at archive root: {name}'
            lower = name.lower()
            assert lower != 'vok.sdk.dll' and not lower.endswith('.pdb'), f'Forbidden runtime artifact in DH 5 ZIP: {name}'
            assert not any(lower.endswith(ext) for ext in FORBIDDEN_SECRET_SUFFIXES), f'Forbidden secret in DH 5 ZIP: {name}'
        if require_signed:
            assert sorted(names) == DH5_SIGNED_ENTRIES, f'DH 5 signed ZIP must contain exact 8 entries: {sorted(names)}'
        else:
            assert sorted(names) in (DH5_SIGNED_ENTRIES, DH5_UNSIGNED_ENTRIES), f'Unexpected DH 5 ZIP entries: {sorted(names)}'
        metadata = json.loads(archive.read('plugin.metadata').decode('utf-8-sig'))
        assert metadata['PluginName'] == 'Healers Helper'
        assert metadata.get('UpdateSource') == UPDATE_SOURCE_URL, (
            f"DH 5 plugin.metadata UpdateSource mismatch: {metadata.get('UpdateSource')!r}"
        )
        assert metadata['CurrentVersion'] == version + '.0'
        assert any(v.get('Version') == version + '.0' for v in metadata.get('AllowedVersions', []))


def compute_feed_sequence(version):
    parts = version.removeprefix('v').split('.')
    if len(parts) < 3:
        raise ValueError(f'Expected semantic version major.minor.patch, got: {version!r}')
    major, minor, patch = (int(parts[0]), int(parts[1]), int(parts[2]))
    if major < 0 or minor < 0 or patch < 0:
        raise ValueError(f'Negative version component in {version!r}')
    return major * 1_000_000 + minor * 1_000 + patch


def _run_openssl(cmd, env=None):
    merged_env = dict(os.environ)
    merged_env['MSYS_NO_PATHCONV'] = '1'
    if env:
        merged_env.update(env)
    result = subprocess.run(cmd, capture_output=True, text=True, env=merged_env, shell=False, timeout=60)
    if result.returncode != 0:
        raise RuntimeError(
            f'Command failed ({cmd[0]} exit {result.returncode}): {result.stderr.strip() or result.stdout.strip()}'
        )
    return result


def write_update_metadata(dh5_plugin, version, output_path=Path('dist/plugin.metadata')):
    dh5_plugin = Path(dh5_plugin)
    output_path = Path(output_path)
    checksum = hashlib.sha512(dh5_plugin.read_bytes()).hexdigest().upper()
    payload = {
        'PluginName': 'Healers Helper',
        'ProductInfoUrl': PRODUCT_INFO_URL,
        'UpdateSource': UPDATE_SOURCE_URL,
        'CurrentVersion': f'{version}.0',
        'Sequence': compute_feed_sequence(version),
        'MinimumVersion': None,
        'AllowedVersions': [
            {
                'Version': f'{version}.0',
                'Url': f'{PRODUCT_INFO_URL}/releases/download/v{version}/HealersHelper-{version}-dh5-plugin.zip',
                'Checksum': checksum,
            }
        ],
    }
    output_path.parent.mkdir(parents=True, exist_ok=True)
    output_path.write_text(json.dumps(payload, indent=2) + '\n', encoding='utf-8')
    return output_path


def sign_update_metadata(metadata_path, key_file=None, require_signed=False):
    metadata_path = Path(metadata_path)
    sig_path = metadata_path.with_name(metadata_path.name + '.sig')
    key_bytes = resolve_key_bytes(key_file)
    if key_bytes is None:
        if require_signed:
            raise RuntimeError(
                'Author signing key is required to sign plugin.metadata '
                '(supply --key-file, DH_AUTHOR_KEY_FILE, DH_AUTHOR_KEY_B64, or DH5_AUTHOR_KEY_B64).'
            )
        if sig_path.exists():
            sig_path.unlink()
        return None

    openssl_exe = find_openssl()
    with tempfile.TemporaryDirectory(prefix='dh5-meta-sign-') as temp_dir:
        root = Path(temp_dir)
        key_path = root / 'author.key'
        pub_path = root / 'author.pub.pem'
        key_path.write_bytes(key_bytes)
        if os.name != 'nt':
            os.chmod(key_path, 0o600)

        _run_openssl([openssl_exe, 'pkey', '-in', str(key_path), '-pubout', '-out', str(pub_path)])
        _run_openssl([
            openssl_exe, 'dgst', '-sha256',
            '-sign', str(key_path),
            '-out', str(sig_path),
            str(metadata_path),
        ])
        _run_openssl([
            openssl_exe, 'dgst', '-sha256',
            '-verify', str(pub_path),
            '-signature', str(sig_path),
            str(metadata_path),
        ])
    return sig_path


def package_all(require_signed=False, key_file=None):
    version_info = json.loads(Path('dist/version.json').read_text(encoding='utf-8'))
    version = version_info['version']
    must_be_signed = require_signed or bool(version_info.get('publish'))

    dh4_plugin = Path(f'dist/HealersHelper-{version}-dh4-plugin.zip')
    dh5_plugin = Path(f'dist/HealersHelper-{version}-dh5-plugin.zip')
    validate_dh4_zip(dh4_plugin, version)
    validate_dh5_zip(dh5_plugin, version, require_signed=must_be_signed)
    update_metadata = write_update_metadata(dh5_plugin, version)
    update_metadata_sig = sign_update_metadata(update_metadata, key_file=key_file, require_signed=must_be_signed)

    # Explicit source allowlist: never ship downloaded SDKs, build output, private keys, or git internals.
    source = Path(f'dist/HealersHelper-{version}-source.zip')
    with zipfile.ZipFile(source, 'w', zipfile.ZIP_DEFLATED) as archive:
        for directory in SOURCE_DIRECTORIES:
            for path in sorted(Path(directory).rglob('*')):
                if path.is_file() and not is_forbidden_source_path(path):
                    archive.write(path, path.as_posix())
        for name in SOURCE_ROOT_FILES:
            archive.write(name, name)

    files = [
        dh4_plugin,
        dh5_plugin,
        source,
        update_metadata,
    ]
    if update_metadata_sig is not None:
        files.append(update_metadata_sig)
    files.extend([
        Path('dist/contracts.json'),
        Path('dist/version.json'),
    ])
    Path('dist/SHA256SUMS.txt').write_text(
        ''.join(f'{hashlib.sha256(p.read_bytes()).hexdigest()}  {p.name}\n' for p in files),
        encoding='utf-8',
    )
    sig_note = ' + plugin.metadata.sig' if update_metadata_sig is not None else ''
    print(f'PASS DH 4 + DH 5 plugin contents, metadata versions, ZIP integrity; plugin.metadata{sig_note}, separate source archive and SHA256SUMS.txt created')


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--key-file', default=None)
    parser.add_argument('--require-signed', action='store_true')
    args = parser.parse_args(argv)
    package_all(require_signed=args.require_signed, key_file=args.key_file)


if __name__ == '__main__':
    main()
