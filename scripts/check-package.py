import pathlib
import sys
import xml.etree.ElementTree as ET
import zipfile

artifacts = pathlib.Path(sys.argv[1])
package = artifacts / 'Sunmeat.Portal.1.0.0.nupkg'
ftp = artifacts / 'Sunmeat.Portal.Ftp.1.0.0.nupkg'
assert set(artifacts.glob('*.nupkg')) == {package, ftp}
frameworks = ('net8.0', 'net9.0', 'net10.0', 'net11.0')
with zipfile.ZipFile(package) as archive:
    assert archive.testzip() is None
    expected = {'README.md', 'README.uk.md', 'portal.png'}
    expected.update(f'lib/{framework}/Sunmeat.Portal.dll' for framework in frameworks)
    assert expected <= set(archive.namelist())
    for item in ('README.md', 'README.uk.md', 'portal.png'):
        source = pathlib.Path(item if item.endswith('.md') else 'docs/portal.png')
        assert archive.read(item).replace(b'\r\n', b'\n') == source.read_bytes().replace(b'\r\n', b'\n')
    metadata = ET.fromstring(archive.read('Sunmeat.Portal.nuspec')).find('{*}metadata')
    for field, value in {'id': 'Sunmeat.Portal', 'version': '1.0.0', 'license': 'MIT',
                         'icon': 'portal.png', 'readme': 'README.md'}.items():
        assert metadata.findtext('{*}'+field) == value, field
    assert not metadata.findall('.//{*}dependency')
with zipfile.ZipFile(package.with_suffix('.snupkg')) as archive:
    assert archive.testzip() is None
    assert all(f'lib/{framework}/Sunmeat.Portal.pdb' in archive.namelist() for framework in frameworks)
print(f'{package}: verified')

with zipfile.ZipFile(ftp) as archive:
    assert archive.testzip() is None
    expected = {'ftp.md', 'portal.png'}
    expected.update(f'lib/{framework}/Sunmeat.Portal.Ftp.dll' for framework in frameworks)
    assert expected <= set(archive.namelist())
    metadata = ET.fromstring(archive.read('Sunmeat.Portal.Ftp.nuspec')).find('{*}metadata')
    for field, value in {'id': 'Sunmeat.Portal.Ftp', 'version': '1.0.0', 'license': 'MIT',
                         'icon': 'portal.png', 'readme': 'ftp.md'}.items():
        assert metadata.findtext('{*}' + field) == value, field
    groups = metadata.findall('{*}dependencies/{*}group')
    assert {group.attrib['targetFramework'] for group in groups} == set(frameworks)
    for group in groups:
        assert {dependency.attrib['id']: dependency.attrib['version'] for dependency in group} == {
            'Sunmeat.Portal': '1.0.0', 'FluentFTP': '55.1.0'
        }
with zipfile.ZipFile(ftp.with_suffix('.snupkg')) as archive:
    assert archive.testzip() is None
    assert all(f'lib/{framework}/Sunmeat.Portal.Ftp.pdb' in archive.namelist() for framework in frameworks)
print(f'{ftp}: verified')
