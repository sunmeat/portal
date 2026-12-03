"""Run Portal against loopback FTP, explicit FTPS, and implicit FTPS servers."""
import os
from pathlib import Path
import subprocess
import shutil
import sys
import tempfile
import threading
from xml.sax.saxutils import quoteattr

from pyftpdlib.authorizers import DummyAuthorizer
from pyftpdlib.handlers import FTPHandler, TLS_FTPHandler
from pyftpdlib.servers import FTPServer


class ImplicitTlsHandler(TLS_FTPHandler):
    def on_connect(self):
        self.secure_connection(self.ssl_context)


repository = Path(__file__).resolve().parent.parent
example = repository / 'examples/FtpVerification/FtpVerification.csproj'
feed = Path(sys.argv[1]).resolve() if len(sys.argv) > 1 else None
with tempfile.TemporaryDirectory(prefix='portal-ftp-') as directory:
    root = Path(directory)
    project = example
    process_env = dict(os.environ)
    if feed is not None:
        app = root / "consumer"
        app.mkdir()
        project = app / "Consumer.csproj"
        project.write_text('''<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net11.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Sunmeat.Portal.Ftp" Version="1.0.0" />
  </ItemGroup>
</Project>
''', encoding="utf-8")
        shutil.copyfile(example.with_name("Program.cs"), app / "Program.cs")
        packages = root / "packages"
        process_env["NUGET_PACKAGES"] = str(packages)
        config = app / "NuGet.Config"
        config.write_text(f'''<configuration>
  <packageSources>
    <clear />
    <add key="local" value={quoteattr(str(feed))} />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="local">
      <package pattern="Sunmeat.Portal" />
      <package pattern="Sunmeat.Portal.Ftp" />
    </packageSource>
    <packageSource key="nuget.org"><package pattern="*" /></packageSource>
  </packageSourceMapping>
</configuration>
''', encoding="utf-8")
        subprocess.run(["dotnet", "restore", str(project), "--configfile", str(config)],
                       env=process_env, check=True)
        for package_id in ("Sunmeat.Portal", "Sunmeat.Portal.Ftp"):
            name = package_id.lower()
            installed = packages / name / "1.0.0" / f"{name}.1.0.0.nupkg"
            assert installed.read_bytes() == (feed / f"{package_id}.1.0.0.nupkg").read_bytes()
        subprocess.run(["dotnet", "build", str(project), "-c", "Release", "--no-restore"],
                       env=process_env, check=True)

    (root / 'root').mkdir()
    (root / 'certs').mkdir()
    (root / 'subject.ext').write_text(
        'subjectAltName=IP:127.0.0.1\nbasicConstraints=CA:FALSE\nextendedKeyUsage=serverAuth\n',
        encoding='ascii',
    )
    subprocess.run(['openssl', 'req', '-new', '-x509', '-newkey', 'rsa:2048', '-nodes',
                    '-keyout', 'ca.key', '-out', 'ca.pem', '-days', '1', '-subj', '/CN=Portal Test CA'],
                   cwd=root, check=True, capture_output=True)
    subprocess.run(['openssl', 'req', '-new', '-newkey', 'rsa:2048', '-nodes', '-keyout', 'server.key',
                    '-out', 'server.csr', '-subj', '/CN=127.0.0.1'], cwd=root, check=True, capture_output=True)
    subprocess.run(['openssl', 'x509', '-req', '-in', 'server.csr', '-CA', 'ca.pem', '-CAkey', 'ca.key',
                    '-CAcreateserial', '-out', 'server.pem', '-days', '1', '-extfile', 'subject.ext'],
                   cwd=root, check=True, capture_output=True)

    authorizer = DummyAuthorizer()
    authorizer.add_user('portal-test', 'local-fixture-password', str(root), perm='elradfmw')
    for handler, transport, passive in (
        (FTPHandler, 'PlainFtp', 'ClassicSameHost'),
        (TLS_FTPHandler, 'ExplicitTls', 'Extended'),
        (ImplicitTlsHandler, 'ImplicitTls', 'Extended'),
    ):
        # Use a fresh concrete class so TLS context is never inherited from another test server.
        handler = type('FixtureHandler', (handler,), {
            'authorizer': authorizer, 'certfile': str(root / 'server.pem'),
            'keyfile': str(root / 'server.key'), 'tls_control_required': True,
            'tls_data_required': True, 'ssl_context': None,
        })
        server = FTPServer(('127.0.0.1', 0), handler)
        port = server.socket.getsockname()[1]
        thread = threading.Thread(target=server.serve_forever, kwargs={'timeout': 0.1, 'handle_exit': False}, daemon=True)
        thread.start()
        try:
            run = ['dotnet', 'run', '--project', str(project), '-c', 'Release', '--no-build', '--',
                   str(port), transport, passive]
            env = {**process_env, 'SSL_CERT_FILE': str(root / 'ca.pem'), 'SSL_CERT_DIR': str(root / 'certs')}
            if transport == 'ExplicitTls':
                rejected = {**env, 'SSL_CERT_FILE': str(root / 'missing.pem')}
                subprocess.run([*run, 'reject'], env=rejected, check=True, timeout=60)
                subprocess.run([*run, 'wrong-host'], env=env, check=True, timeout=60)
            subprocess.run(run, env=env, check=True, timeout=60)
            assert not list((root / 'root').iterdir()), 'Transfer left files or staging data'
        finally:
            server.close_all()
            thread.join(timeout=3)
