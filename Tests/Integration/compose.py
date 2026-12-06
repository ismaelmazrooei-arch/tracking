import asyncio
import argparse
import concurrent.futures
import json
import math
import os
import secrets
import socket
import ssl
import subprocess
import tempfile
import time
import urllib.error
import urllib.request
import uuid
from pathlib import Path


ROOT = Path(__file__).resolve().parents[4]


def local_port():
    with socket.socket() as listener:
        listener.bind(('127.0.0.1', 0))
        return listener.getsockname()[1]


def verify_stack(sql, backend_image, frontend_image, browser_test=False):
    with tempfile.TemporaryDirectory(prefix='visitor-compose-') as scratch:
        directory = Path(scratch)
        override = directory / 'compose.local.yaml'
        certificate = directory / 'fullchain.pem'
        subprocess.run(['openssl', 'req', '-x509', '-newkey', 'rsa:2048', '-nodes', '-days', '1',
                        '-subj', '/CN=localhost', '-addext', 'subjectAltName=DNS:localhost',
                        '-keyout', str(directory / 'privkey.pem'), '-out', str(certificate)],
                       check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=15)
        http_port = local_port()
        https_port = local_port()
        override.write_text(
            'services:\n'
            + f'  backend-api: {{ image: {json.dumps(backend_image)} }}\n'
            + f'  frontend: {{ image: {json.dumps(frontend_image)} }}\n'
            + '  nginx:\n'
            + '    ports: !override\n'
            + f'      - "127.0.0.1:{http_port}:80"\n'
            + f'      - "127.0.0.1:{https_port}:443"\n'
        )
        project = 'visitor-rehearsal-' + secrets.token_hex(4)
        network = f'172.31.{secrets.randbelow(192) + 32}'
        database_password = secrets.token_hex(24)
        administrator_password = secrets.token_hex(24)
        variables = dict(os.environ, POSTGRES_DB='rehearsal', POSTGRES_USER='rehearsal',
                         POSTGRES_PASSWORD=database_password, Jwt__Key=secrets.token_hex(32),
                         ConnectionStrings__Postgres=f'Host=postgres;Database=rehearsal;Username=rehearsal;Password={database_password}',
                         ConnectionStrings__Valkey='valkey:6379', Tracking__HistoryRetentionDays='0',
                         BootstrapAdmin__Username='rehearsal-admin', BootstrapAdmin__Password=administrator_password,
                         VISITOR_PUBLIC_HOST='localhost', VISITOR_HTTP_PORT=str(http_port),
                         VISITOR_HTTPS_PORT=str(https_port), VISITOR_PUBLIC_HTTPS_PORT='', VISITOR_TLS_DIR=str(directory),
                         VISITOR_NETWORK_SUBNET=network + '.0/24', VISITOR_PROXY_IP=network + '.10')
        command = ['docker', 'compose', '--env-file', '/dev/null', '-p', project, '-f',
                   'docker-compose.production.yml', '-f', str(override)]

        def compose(*arguments, **kwargs):
            return subprocess.run(command + list(arguments), env=variables, cwd=ROOT, timeout=200, check=True, **kwargs)

        try:
            compose('config', '--quiet')
            compose('up', '-d', '--no-build', '--pull', 'never', '--wait', 'postgres', 'valkey')
            with sql.open('rb') as source:
                compose('exec', '-T', 'postgres', 'psql', '-q', '-X', '-v', 'ON_ERROR_STOP=1', '-U',
                        'rehearsal', '-d', 'rehearsal', stdin=source, stdout=subprocess.DEVNULL)
            compose('up', '-d', '--no-build', '--pull', 'never', '--wait')
            origin = f'https://localhost:{https_port}'
            tls = ssl.create_default_context(cafile=str(certificate))
            opener = urllib.request.build_opener(urllib.request.HTTPSHandler(context=tls))
            with opener.open(f'http://127.0.0.1:{http_port}/health/ready?from=redirect', timeout=10) as response:
                assert response.url == origin + '/health/ready?from=redirect'
                assert response.read() == b'Healthy'
            for path, expected in (('/', b'<app-root>'), ('/health/ready', b'Healthy')):
                with urllib.request.urlopen(origin + path, context=tls, timeout=10) as response:
                    assert expected in response.read()
                    assert response.headers.get('Strict-Transport-Security')

            def post(path, body, token=None):
                headers = {'Content-Type': 'application/json'}
                if token:
                    headers['Authorization'] = f'Bearer {token}'
                request = urllib.request.Request(origin + path, data=json.dumps(body).encode(), headers=headers)
                return urllib.request.urlopen(request, context=tls, timeout=12)

            with post('/api/v1/auth/login', {'username': 'rehearsal-admin', 'password': administrator_password}) as response:
                token = json.load(response)['data']['token']
            preflight = urllib.request.Request(origin + '/api/v1/auth/login', method='OPTIONS', headers={
                'Origin': 'http://localhost:4200', 'Access-Control-Request-Method': 'POST',
                'Access-Control-Request-Headers': 'content-type,x-session-mode',
            })
            with urllib.request.urlopen(preflight, context=tls, timeout=10) as response:
                assert response.status == 204
                assert 'Access-Control-Allow-Origin' not in response.headers
            for hub in ('tracking', 'notifications'):
                negotiation = f'/hubs/{hub}/negotiate?negotiateVersion=1'
                with post(negotiation, {}, token) as response:
                    assert any(entry['transport'] == 'WebSockets' for entry in json.load(response)['availableTransports'])
                try:
                    post(negotiation, {})
                except urllib.error.HTTPError as error:
                    assert error.code == 401
                else:
                    raise AssertionError(f'Anonymous {hub} negotiation succeeded.')
            print('Production Compose passed the HTTPS redirect, schema readiness, login, CORS denial and authorization for both hubs.')

            def read_snapshot(_):
                start = time.perf_counter()
                request = urllib.request.Request(origin + '/api/v1/tracking/locations',
                                                 headers={'Authorization': f'Bearer {token}'})
                with urllib.request.urlopen(request, context=tls, timeout=10) as response:
                    assert json.load(response)['data'] == []
                return (time.perf_counter() - start) * 1000

            read_snapshot(0)
            with concurrent.futures.ThreadPoolExecutor(8) as pool:
                timings = sorted(pool.map(read_snapshot, range(40)))
            print(f'Local load smoke passed 40 authenticated tracking reads at concurrency 8 '
                  f'(p95 {timings[math.ceil(.95 * len(timings)) - 1]:.0f} ms).')
            if browser_test:
                from browser import verify_browser

                with post('/api/v1/customers', {'customerCode': 'BROWSER-HISTORY', 'businessName': 'Customer browser fixture',
                          'latitude': 35.1, 'longitude': 51.1, 'isActive': True}, token) as response:
                    assert response.status == 201

                def queue_notification():
                    with post('/api/v1/notifications', {'requestId': str(uuid.uuid4()), 'type': 0,
                              'title': 'Browser fixture', 'message': 'Delivered through the authorized hub', 'role': 'Admin'},
                              token) as response:
                        assert json.load(response)['data']['createdCount'] == 1

                asyncio.run(verify_browser(origin, certificate, directory, local_port(),
                                           'rehearsal-admin', administrator_password, queue_notification))
        finally:
            compose('down', '--volumes', '--timeout', '5')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description='Rehearse Compose with prebuilt local images and reviewed migration SQL.')
    parser.add_argument('sql', type=Path, help='Reviewed idempotent forward migration script.')
    parser.add_argument('backend_image', help='Local API runtime image tag.')
    parser.add_argument('frontend_image', help='Local Angular production image tag.')
    parser.add_argument('--browser', action='store_true', help='Verify HTTPS and Angular workflows in headless Chrome.')
    args = parser.parse_args()
    verify_stack(args.sql, args.backend_image, args.frontend_image, args.browser)
