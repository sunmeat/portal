import os
import pathlib
import shutil
import subprocess
import sys
import tempfile

archive = pathlib.Path(sys.argv[1]).resolve()
example = pathlib.Path('examples/QuickStart/Program.cs')
with tempfile.TemporaryDirectory(prefix='portal-consumer-') as work:
    root = pathlib.Path(work)
    app = root / 'app'
    app.mkdir()
    env = {**os.environ, 'NUGET_PACKAGES': str(root / 'packages')}
    project = app / 'Consumer.csproj'
    project.write_text('''<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net11.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Sunmeat.Portal" Version="1.0.0" />
  </ItemGroup>
</Project>
''', encoding='utf-8')
    shutil.copyfile(example, app / 'Program.cs')
    subprocess.run(['dotnet', 'restore', str(project), '--source', str(archive)], env=env, check=True)
    installed = root / 'packages/sunmeat.portal/1.0.0/sunmeat.portal.1.0.0.nupkg'
    assert installed.read_bytes() == (archive / 'Sunmeat.Portal.1.0.0.nupkg').read_bytes()
    subprocess.run(['dotnet', 'run', '--project', str(project), '-c', 'Release', '--no-restore'], env=env, check=True)
