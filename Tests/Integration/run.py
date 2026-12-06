import argparse
import csv
import io
import concurrent.futures
import json
import os
import secrets
import socket
import ssl
import subprocess
import tempfile
import time
import urllib.error
import urllib.request
from pathlib import Path
from xml.etree import ElementTree
from zipfile import ZipFile

parser = argparse.ArgumentParser(description='Verify the API against disposable Docker dependencies.')
parser.add_argument('artifacts', help='Absolute --artifacts-path used for the API debug build.')
parser.add_argument('--edge', action='store_true', help='Also verify Nginx HTTPS and WebSocket proxying with a temporary certificate.')
args = parser.parse_args()
artifacts = str(Path(args.artifacts).resolve())
root = str(Path(__file__).resolve().parents[4])
backend = root + '/backend/VisitorTracking.Api'
binary = artifacts + '/bin/VisitorTracking.Api/debug/VisitorTracking.Api.dll'
containers = []
processes = []
temporary_dirs = []


def docker(*args):
    return subprocess.check_output(['docker', *args], text=True, timeout=30).strip()


def container(image, port, *options):
    ident = docker('run', '--detach', '--rm', '--pull', 'never', '--publish',
                   f'127.0.0.1::{port}', *options, image)
    containers.append(ident)
    return ident, int(docker('port', ident, f'{port}/tcp').rsplit(':', 1)[1])


def wait_for(probe, attempts=120):
    for _ in range(attempts):
        try:
            if probe():
                return
        except (OSError, subprocess.SubprocessError):
            pass
        time.sleep(0.25)
    raise RuntimeError('Probe timed out')


def free_port():
    with socket.socket() as sock:
        sock.bind(('127.0.0.1', 0))
        return sock.getsockname()[1]


def request(method, path, body=None, token=None):
    headers = {'Content-Type': 'application/json'}
    if token:
        headers['Authorization'] = f'Bearer {token}'
    query = urllib.request.Request(base + path, method=method, headers=headers,
        data=None if body is None else json.dumps(body).encode())
    try:
        with urllib.request.urlopen(query, timeout=18) as response:
            content = response.read()
            return response.status, json.loads(content) if content and 'json' in response.headers['Content-Type'] else None, response.headers
    except urllib.error.HTTPError as error:
        content = error.read()
        return error.code, json.loads(content) if content and 'json' in error.headers.get('Content-Type', '') else None, error.headers


def check(status, result):
    assert result[0] == status, (status, result[0], result[1])
    return result[1]['data'] if result[1] and 'success' in result[1] else result[1]


def zone(code, west, south, east, north, active=True):
    return {'code': code, 'name': code, 'color': '#3498db', 'isActive': active, 'boundary': {
        'type': 'Polygon', 'coordinates': [[[west,south],[east,south],[east,north],[west,north],[west,south]]]
    }}


def start_api(executable, variables, port, expected_ready=200):
    with open(Path(artifacts) / 'integration-api.log', 'a') as log:
        process = subprocess.Popen(['dotnet', executable, '--urls', f'http://127.0.0.1:{port}'],
            cwd=backend, env=dict(variables, ASPNETCORE_ENVIRONMENT='Development'), stdout=log, stderr=log)
    processes.append(process)
    wait_for(lambda: request('GET', '/health/live')[0] == 200)
    check(expected_ready, request('GET', '/health/ready'))
    return process


def customer(code, latitude, longitude):
    return {'customerCode': code, 'businessName': 'Customer ' + code,
            'latitude': latitude, 'longitude': longitude, 'isActive': True}


def verify_edge(api_port):
    scratch = tempfile.TemporaryDirectory(prefix='visitor-nginx-')
    temporary_dirs.append(scratch)
    directory = Path(scratch.name)
    certificate = directory / 'fullchain.pem'
    subprocess.run(['openssl', 'req', '-x509', '-newkey', 'rsa:2048', '-nodes', '-days', '1',
        '-subj', '/CN=localhost', '-addext', 'subjectAltName=DNS:localhost',
        '-keyout', str(directory / 'privkey.pem'), '-out', str(certificate)], check=True,
        stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=15)
    http_port, https_port, frontend_port = free_port(), free_port(), free_port()
    dist = root + '/frontend-admin/dist/frontend-admin/browser'
    if not Path(dist, 'index.html').is_file():
        raise RuntimeError('Build the Angular production bundle before running the edge check.')
    frontend = subprocess.Popen(['python3', '-m', 'http.server', str(frontend_port), '--bind', '127.0.0.1',
                                 '--directory', dist], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    processes.append(frontend)
    config = Path(root, 'deploy/nginx/default.conf.template').read_text()
    config = config.replace('${VISITOR_PUBLIC_HOST}', 'localhost')
    config = config.replace('${VISITOR_PUBLIC_HTTPS_PORT}', str(https_port))
    config = config.replace('listen 80 default_server;', f'listen 127.0.0.1:{http_port} default_server;')
    config = config.replace('listen 443 ssl default_server;', f'listen 127.0.0.1:{https_port} ssl default_server;')
    config = config.replace('backend-api:8080', f'127.0.0.1:{api_port}').replace('frontend:8080', f'127.0.0.1:{frontend_port}')
    config_file = directory / 'default.conf'
    config_file.write_text(config)
    ident = docker('run', '-d', '--rm', '--pull', 'never', '--network', 'host',
                   '-v', f'{directory}:/etc/nginx/tls:ro',
                   '-v', f'{config_file}:/etc/nginx/conf.d/default.conf:ro', 'nginx:stable-alpine')
    containers.append(ident)
    origin = f'https://localhost:{https_port}'
    verify = ssl.create_default_context(cafile=str(certificate))
    wait_for(lambda: urllib.request.urlopen(origin + '/health/ready', context=verify, timeout=2).status == 200)
    with urllib.request.urlopen(origin + '/', context=verify, timeout=5) as response:
        assert b'<app-root>' in response.read()
        assert response.headers['Strict-Transport-Security'].startswith('max-age=')
    with urllib.request.urlopen(f'http://127.0.0.1:{http_port}/edge-health', timeout=2) as response:
        assert response.status == 200
    print('Nginx production rules passed Angular, HTTPS and API health checks.', flush=True)
    return origin, certificate



try:
    password = secrets.token_hex(18)
    postgres, port = container('postgis/postgis:16-3.4', 5432, '-e', 'POSTGRES_USER=smoke',
                               '-e', 'POSTGRES_DB=smoke', '-e', f'POSTGRES_PASSWORD={password}')
    valkey, valkey_port = container('valkey/valkey:8-alpine', 6379)
    wait_for(lambda: 'accepting connections' in docker('exec', postgres, 'pg_isready', '-h', '127.0.0.1', '-U', 'smoke', '-d', 'smoke'))
    wait_for(lambda: docker('exec', valkey, 'valkey-cli', 'PING') == 'PONG')
    env = dict(os.environ, ASPNETCORE_ENVIRONMENT='Production', ArtifactsPath=artifacts,
               ConnectionStrings__Postgres=f'Host=127.0.0.1;Port={port};Database=smoke;Username=smoke;Password={password}',
               ConnectionStrings__Valkey=f'127.0.0.1:{valkey_port}', Jwt__Key=secrets.token_hex(32),
               BootstrapAdmin__Username='', BootstrapAdmin__Password='',
               Serilog__MinimumLevel__Override__Microsoft='Fatal')
    api_port = free_port()
    base = f'http://127.0.0.1:{api_port}'
    unmigrated = start_api(binary, env, api_port, expected_ready=503)
    unmigrated.terminate()
    unmigrated.wait(timeout=10)
    subprocess.run(['dotnet', 'ef', 'database', 'update', '--no-build'],
                   cwd=backend, env=env, check=True, stdout=subprocess.DEVNULL, timeout=60)
    password = secrets.token_hex(18)
    credentials = {'username': 'roster-admin', 'password': password}
    start_api(binary, dict(env, BootstrapAdmin__Username=credentials['username'],
                           BootstrapAdmin__Password=password), api_port)
    status, legacy_body, _ = request('POST', '/api/auth/login', credentials)
    assert status == 200
    admin = legacy_body['token']

    def api_request(method, path, body=None, token=admin):
        return request(method, '/api/v1' + path, body, token)

    def register(username, role):
        return check(201, api_request('POST', '/auth/staff', {
            'username': username, 'password': password, 'fullName': username,
            'phoneNumber': '+12025550123', 'role': role
        }))['id']

    own_supervisor = register('supervisor-own', 'Supervisor')
    other_supervisor = register('supervisor-other', 'Supervisor')
    own_visitor = register('visitor-own', 'Visitor')
    other_visitor = register('visitor-other', 'Visitor')
    shared = check(201, api_request('POST', '/zones', zone('SHARED', 51, 35, 51.2, 35.2)))['zone']['id']
    own_zone = check(201, api_request('POST', '/zones', zone('OWN-ZONE', 51.2, 35, 51.4, 35.2)))['zone']['id']
    other_zone = check(201, api_request('POST', '/zones', zone('OTHER-ZONE', 51.4, 35, 51.6, 35.2)))['zone']['id']
    check(201, api_request('POST', '/customers', customer('ORIGINAL', 35.1, 51.1)))

    def create_team(code, supervisor):
        return check(201, api_request('POST', '/teams', {
            'name': code, 'code': code, 'supervisorId': supervisor, 'isActive': True,
        }))['id']

    own_team = create_team('TEAM-OWN', own_supervisor)
    other_team = create_team('TEAM-OTHER', other_supervisor)
    check(204, api_request('PUT', f'/teams/{own_team}/zones', {'zoneIds': [shared, own_zone]}))
    check(204, api_request('PUT', f'/teams/{other_team}/zones', {'zoneIds': [shared, other_zone]}))
    check(409, api_request('DELETE', f'/zones/{own_zone}'))

    def move(id, name, team):
        return check(200, api_request('PUT', f'/visitors/{id}', {
            'fullName': name, 'teamId': team, 'isActive': True,
        }))

    move(own_visitor, 'visitor-own', own_team)
    move(other_visitor, 'visitor-other', other_team)
    check(400, api_request('PUT', f'/visitors/{own_visitor}/zones', {'zoneIds': [other_zone]}))
    check(400, api_request('PUT', f'/visitors/{own_visitor}/zones', {}))
    check(204, api_request('PUT', f'/visitors/{own_visitor}/zones', {'zoneIds': [shared, own_zone]}))
    check(204, api_request('PUT', f'/visitors/{other_visitor}/zones', {'zoneIds': [shared, other_zone]}))
    assert set(check(200, api_request('GET', f'/supervisors/{own_supervisor}'))['zoneIds']) == {shared, own_zone}

    own_id = check(201, api_request('POST', '/customers', customer('OWN', 35.1, 51.1)))['customer']['id']
    other_id = check(201, api_request('POST', '/customers', customer('OTHER', 35.12, 51.12)))['customer']['id']
    foreign_id = check(201, api_request('POST', '/customers', customer('FOREIGN', 35.1, 51.5)))['customer']['id']
    check(204, api_request('PUT', f'/customers/{own_id}/visitor', {'visitorId': own_visitor}))
    check(204, api_request('PUT', f'/customers/{other_id}/visitor', {'visitorId': other_visitor}))

    def login(username):
        return check(200, request('POST', '/api/v1/auth/login', {'username': username, 'password': password}))['token']

    supervisor = login('supervisor-own')
    own_bearer = login('visitor-own')
    other_bearer = login('visitor-other')
    assert [row['id'] for row in check(200, api_request('GET', '/teams', token=supervisor))['items']] == [own_team]
    assert [row['id'] for row in check(200, api_request('GET', '/visitors', token=supervisor))['items']] == [own_visitor]
    assert {row['id'] for row in check(200, api_request('GET', '/zones', token=supervisor))['items']} == {shared, own_zone}
    assert {row['properties']['code'] for row in check(200, api_request('GET', '/zones/overlay', token=supervisor))['features']} == {'SHARED', 'OWN-ZONE'}
    for path in (f'/teams/{other_team}', f'/visitors/{other_visitor}', f'/zones/{other_zone}',
                 f'/customers/{other_id}', f'/customers/{foreign_id}', f'/customers/{other_id}/visitor'):
        check(404, api_request('GET', path, token=supervisor))
    assert [row['id'] for row in check(200, api_request('GET', f'/customers/{own_id}/visitor', token=supervisor))['eligibleVisitors']] == [own_visitor]
    check(400, api_request('PUT', f'/customers/{own_id}/visitor', {'visitorId': other_visitor}, supervisor))
    check(403, api_request('POST', '/customers', customer('OUTSIDE', 35.1, 51.5), supervisor))
    check(403, request('POST', '/api/customers', {'name': 'Spoofed', 'zoneId': shared,
              'location': {'x': 51.5, 'y': 35.1}}, supervisor))
    check(200, request('POST', '/api/customers', {'name': 'Legacy in scope', 'location': {'x': 51.05, 'y': 35.05}}, supervisor))
    available = check(201, api_request('POST', '/customers', customer('SUPERVISOR-ASSIGNABLE', 35.07, 51.07), supervisor))
    assigned_id = available['customer']['id']
    check(204, api_request('PUT', f'/customers/{assigned_id}/visitor', {'visitorId': own_visitor}, supervisor))
    assert check(200, api_request('GET', f'/customers/{assigned_id}'))['assignedVisitor']['id'] == own_visitor
    visible = check(200, api_request('GET', '/customers', token=supervisor))['items']
    assert own_id in {row['id'] for row in visible} and not {other_id, foreign_id}.intersection(row['id'] for row in visible)
    legacy = check(200, request('GET', '/api/customers', token=supervisor))
    assert own_id in {row['id'] for row in legacy} and not {other_id, foreign_id}.intersection(row['id'] for row in legacy)
    markers = check(200, api_request('GET', '/customers/map?west=51&south=35&east=52&north=36', token=supervisor))['items']
    assert own_id in {row['id'] for row in markers} and not {other_id, foreign_id}.intersection(row['id'] for row in markers)
    zone_customers = check(200, api_request('GET', f'/zones/{shared}/customers', token=supervisor))
    assert own_id in {row['id'] for row in zone_customers['items']} and other_id not in {row['id'] for row in zone_customers['items']}
    export = urllib.request.Request(base + '/api/v1/customers/export', headers={'Authorization': f'Bearer {supervisor}'})
    with urllib.request.urlopen(export, timeout=10) as response:
        codes = {row['customerCode'] for row in csv.DictReader(io.StringIO(response.read().decode('utf-8-sig')))}
        assert 'OWN' in codes and not {'OTHER','FOREIGN'}.intersection(codes)
    check(204, api_request('PUT', '/roles/Visitor/permissions/Customers.View', {'allowed': True}))
    check(204, api_request('PUT', '/roles/Visitor/permissions/Zones.View', {'allowed': True}))
    check(204, api_request('PUT', '/roles/Visitor/permissions/Tracking.View', {'allowed': True}))
    assert {row['id'] for row in check(200, api_request('GET', '/customers', token=own_bearer))['items']} == {own_id, assigned_id}
    assert {row['id'] for row in check(200, api_request('GET', '/zones', token=own_bearer))['items']} == {shared, own_zone}
    check(409, api_request('PUT', f'/users/{own_visitor}', {'role': 'Viewer', 'isActive': True}))


    from datetime import datetime, timezone, timedelta
    def location(bearer, sequence, timestamp):
        return api_request('POST', '/tracking/locations', {'latitude': 35.1, 'longitude': 51.1,
            'accuracy': 12, 'deviceId': 'smoke', 'sequenceNumber': sequence, 'timestamp': timestamp.isoformat()}, bearer)

    check(409, location(own_bearer, 1, datetime.now(timezone.utc)))
    with concurrent.futures.ThreadPoolExecutor(2) as pool:
        calls = list(pool.map(lambda _: api_request('POST', '/shifts/start', token=own_bearer), range(2)))
    assert sorted(result[0] for result in calls) == [200, 409], calls
    own_shift = check(200, next(result for result in calls if result[0] == 200))['id']
    other_shift = check(200, api_request('POST', '/shifts/start', token=other_bearer))['id']
    check(400, location(own_bearer, 1, datetime.now(timezone.utc) - timedelta(minutes=3)))
    now = datetime.now(timezone.utc)
    check(200, location(own_bearer, 2, now))
    check(204, location(own_bearer, 2, now))
    check(409, location(own_bearer, 1, now + timedelta(milliseconds=1)))
    next_time = now + timedelta(milliseconds=10)
    if int(next_time.timestamp()) // 300 != int(now.timestamp()) // 300:
        next_time = now + timedelta(microseconds=1)
    check(200, location(own_bearer, 3, next_time))
    check(200, location(other_bearer, 1, datetime.now(timezone.utc)))
    own_history = f'/shifts/{own_shift}/locations'
    assert len(check(200, api_request('GET', own_history, token=own_bearer))) == 1
    assert len(check(200, api_request('GET', own_history, token=supervisor))) == 1
    check(404, api_request('GET', f'/shifts/{other_shift}/locations', token=supervisor))
    wait_for(lambda: bool(docker('exec', valkey, 'valkey-cli', 'GET', f'visitor:{own_visitor}:location')))
    print('Concurrent shift start, timestamp and sequence checks, scoped history, and Valkey projection passed.', flush=True)

    from uuid import uuid4
    today = datetime.now(timezone.utc).date().isoformat()
    starts = datetime.now(timezone.utc) + timedelta(hours=2)
    schedule_input = {'visitorId': own_visitor, 'startsAt': starts.isoformat(),
                      'endsAt': (starts + timedelta(hours=6)).isoformat()}
    check(404, api_request('POST', '/shift-schedules', {**schedule_input, 'visitorId': other_visitor}, supervisor))
    schedule = check(200, api_request('POST', '/shift-schedules', schedule_input, supervisor))
    check(409, api_request('POST', '/shift-schedules', schedule_input, supervisor))
    assert check(200, api_request('GET', '/shift-schedules', token=own_bearer))['totalCount'] == 1
    assert check(200, api_request('GET', '/shift-schedules', token=other_bearer))['totalCount'] == 0
    check(204, api_request('DELETE', '/shift-schedules/' + schedule['id'], token=supervisor))
    assert check(200, api_request('GET', '/shift-schedules', token=own_bearer))['totalCount'] == 0
    plan_input = {'visitorId': own_visitor, 'date': today, 'customerIds': [own_id, assigned_id]}
    check(400, api_request('POST', '/visit-plans', {**plan_input, 'customerIds': [other_id]}, supervisor))
    check(404, api_request('POST', '/visit-plans', {**plan_input, 'visitorId': other_visitor}, supervisor))
    plan = check(200, api_request('POST', '/visit-plans', plan_input, supervisor))
    check(409, api_request('POST', '/visit-plans', plan_input, supervisor))
    reordered = check(200, api_request('PUT', '/visit-plans/' + plan['id'],
        {**plan_input, 'customerIds': [assigned_id, own_id]}, supervisor))
    assert reordered['stops'][0]['customerId'] == assigned_id
    assert reordered['approximateDistanceMetres'] > 0
    assert check(200, api_request('GET', '/visit-plans?from=' + today, token=own_bearer))['totalCount'] == 1
    assert check(200, api_request('GET', '/visit-plans?from=' + today, token=other_bearer))['totalCount'] == 0
    stop = reordered['stops'][1]['id']
    def GPS(latitude, longitude, **fields):
        return {'requestId': str(uuid4()), 'latitude': latitude, 'longitude': longitude, 'accuracy': 14,
                'timestamp': datetime.now(timezone.utc).isoformat(), **fields}
    check_in = f'/visits/{stop}/check-in'
    check_out = f'/visits/{stop}/check-out'
    check(409, api_request('POST', check_out, GPS(35.1, 51.1), own_bearer))
    check(404, api_request('POST', check_in, GPS(35.1, 51.1), other_bearer))
    check(400, api_request('POST', check_in, GPS(35.101, 51.1), own_bearer))
    initial = GPS(35.1005, 51.1)
    with concurrent.futures.ThreadPoolExecutor(2) as pool:
        duplicate = list(pool.map(lambda _: api_request('POST', check_in, initial, own_bearer), range(2)))
    assert check(200, duplicate[0]) == check(200, duplicate[1])
    assert 55 <= check(200, duplicate[0])['checkInDistanceMetres'] < 56
    check(409, api_request('POST', '/shifts/end', token=own_bearer))
    check(400, api_request('POST', check_out, GPS(35.1, 51.1, failed=True), own_bearer))
    finish = GPS(35.1, 51.1, notes='completed in fixture')
    done = check(200, api_request('POST', check_out, finish, own_bearer))
    assert done['status'] == 'Completed' and done['checkOutDistanceMetres'] == 0
    assert check(200, api_request('POST', check_out, finish, own_bearer)) == done
    check(409, api_request('PUT', '/visit-plans/' + plan['id'], plan_input, supervisor))
    route = check(200, api_request('GET', '/routes/' + plan['id'], token=supervisor))
    assert [point['label'] for point in route['planned']] == ['Customer SUPERVISOR-ASSIGNABLE', 'Customer OWN']
    assert [point['label'] for point in route['actual']] == ['Customer OWN']
    check(404, api_request('GET', '/routes/' + plan['id'], token=other_bearer))
    history_path = f'/customers/{own_id}/visits'
    history = check(200, api_request('GET', history_path + '?pageSize=1', token=supervisor))
    assert history['lastVisitedAt'] == done['startedAt']
    assert history['visits']['totalCount'] == 1
    assert history['visits']['items'][0]['id'] == stop
    assert history['visits']['items'][0]['status'] == 'Completed'
    older = check(200, api_request('GET', history_path + '?page=2&pageSize=1', token=supervisor))
    assert older['lastVisitedAt'] == history['lastVisitedAt'] and older['visits']['items'] == []
    empty = check(200, api_request('GET', f'/customers/{assigned_id}/visits', token=supervisor))
    assert empty['lastVisitedAt'] is None and empty['visits']['totalCount'] == 0
    check(400, api_request('GET', history_path + '?pageSize=101', token=supervisor))
    check(401, api_request('GET', history_path, token=None))
    assert check(200, api_request('GET', history_path, token=own_bearer))['visits']['totalCount'] == 1
    for grant in ('Customers.View', 'Visits.View'):
        check(204, api_request('PUT', f'/roles/Visitor/permissions/{grant}', {'allowed': False}))
        check(403, api_request('GET', history_path, token=own_bearer))
        check(204, api_request('PUT', f'/roles/Visitor/permissions/{grant}', {'allowed': True}))

    other_supervisor_token = login('supervisor-other')
    check(404, api_request('GET', history_path, token=other_supervisor_token))
    check(204, api_request('PUT', f'/customers/{own_id}/visitor', {'visitorId': other_visitor}))
    visible_to_new_team = check(200, api_request('GET', history_path, token=other_supervisor_token))
    assert visible_to_new_team['lastVisitedAt'] is None and visible_to_new_team['visits']['totalCount'] == 0
    check(404, api_request('GET', history_path, token=supervisor))
    check(204, api_request('PUT', f'/customers/{own_id}/visitor', {'visitorId': own_visitor}))
    print('Customer history passed paging, last visit and shared-zone isolation after reassignment.', flush=True)
    print('Visit planning, shared-zone isolation, PostGIS distance, and concurrent replay checks passed.', flush=True)

    from urllib.parse import urlencode
    notice = {'requestId': str(uuid4()), 'type': 0, 'title': 'Offline fixture', 'message': 'persisted',
              'teamId': own_team}
    check(404, api_request('POST', '/notifications', {**notice, 'teamId': other_team}, supervisor))
    with concurrent.futures.ThreadPoolExecutor(2) as pool:
        sent = list(pool.map(lambda _: api_request('POST', '/notifications', notice, supervisor), range(2)))
    assert sorted(check(200, result)['createdCount'] for result in sent) == [0, 1]
    feed = check(200, api_request('GET', '/notifications?unread=true', token=own_bearer))
    assert {row['type'] for row in feed['items']} == {'General', 'NewVisitPlan'}
    offline_notice = next(row for row in feed['items'] if row['type'] == 'General')
    assert not check(200, api_request('GET', '/notifications', token=other_bearer))['items']
    read = f"/notifications/{offline_notice['id']}/read"
    check(404, api_request('PUT', read, token=other_bearer))
    check(204, api_request('PUT', read, token=own_bearer))
    check(204, api_request('PUT', read, token=own_bearer))
    assert check(200, api_request('GET', '/notifications', token=own_bearer))['unreadCount'] == 1
    assert check(200, api_request('GET', '/notifications', token=supervisor))['items'][0]['type'] == 'VisitCompleted'
    check(204, api_request('PUT', '/notifications/read-all', token=own_bearer))
    assert check(200, api_request('GET', '/notifications', token=own_bearer))['unreadCount'] == 0
    print('Offline notifications, team scope, duplicate suppression, and read operations passed.', flush=True)

    other_plan = {'visitorId': other_visitor, 'date': today, 'customerIds': [other_id]}
    check(200, api_request('POST', '/visit-plans', other_plan))
    check(403, api_request('GET', '/dashboard', token=own_bearer))
    dashboard = check(200, api_request('GET', '/dashboard?today=' + today, token=supervisor))
    assert dashboard['visitors'] == 1 and dashboard['activeShifts'] == 1
    assert dashboard['today']['planned'] == 2 and dashboard['today']['completed'] == 1 and dashboard['today']['completionPercent'] == 50, dashboard
    assert dashboard['teams'][0]['key'] == 'TEAM-OWN' and dashboard['coverage'][0]['name'] == 'SHARED'
    completed = '?'+urlencode({'from': today, 'status': 'Completed', 'zoneId': shared})
    assert check(200, api_request('GET', '/reports/visits' + completed, token=supervisor))['totalCount'] == 1
    assert check(200, api_request('GET', '/reports/visits?from=' + today + '&teamId=' + other_team, token=supervisor))['totalCount'] == 0
    assert check(200, api_request('GET', '/reports/visits?from=' + today))['totalCount'] == 3
    visited = check(200, api_request('GET', '/reports/customers?from=' + today + '&visited=true', token=supervisor))
    assert [row['id'] for row in visited['items']] == [own_id]
    assert visited['items'][0]['completedVisits'] == 1
    unvisited = check(200, api_request('GET', '/reports/customers?from=' + today + '&visited=false', token=supervisor))
    assert assigned_id in {row['id'] for row in unvisited['items']} and other_id not in {row['id'] for row in unvisited['items']}
    report = urllib.request.Request(base + '/api/v1/reports/visits/export' + completed,
                                     headers={'Authorization': f'Bearer {supervisor}'})
    with urllib.request.urlopen(report, timeout=10) as response:
        rows = list(csv.DictReader(io.StringIO(response.read().decode('utf-8-sig'))))
        assert len(rows) == 1 and rows[0]['customer'] == 'Customer OWN'
    spreadsheet = urllib.request.Request(report.full_url + '&format=xlsx', headers={'Authorization': f'Bearer {supervisor}'})
    with urllib.request.urlopen(spreadsheet, timeout=10) as response, ZipFile(io.BytesIO(response.read())) as archive:
        rows = ElementTree.fromstring(archive.read('xl/worksheets/visits.xml')).findall('.//{*}row')
        assert len(rows) == 2 and 'Customer OWN' in list(rows[1].itertext())
    print('Dashboard totals and percentages, report filters, scope, CSV and XLSX passed.', flush=True)
    node_env = dict(os.environ, HUB_URL=base + '/hubs/tracking', OWN=own_bearer, OTHER=other_bearer,
                    SUPERVISOR=supervisor, ADMIN=admin, OWN_ID=own_visitor, OTHER_ID=other_visitor,
                    OWN_TEAM=own_team, SHARED=shared, OWN_ZONE=own_zone)
    if args.edge:
        origin, certificate = verify_edge(api_port)
        node_env.update(HUB_URL=origin + '/hubs/tracking', NODE_EXTRA_CA_CERTS=str(certificate))
    result = subprocess.run(['node', '-'], cwd=root + '/frontend-admin', env=node_env, input="""
const assert = require('node:assert/strict');
const signalR = require('@microsoft/signalr');
(async () => {
  const url = process.env.HUB_URL;
  const connect = (key, endpoint = url) => new signalR.HubConnectionBuilder().withUrl(endpoint, {
    accessTokenFactory: () => process.env[key],
    transport: signalR.HttpTransportType.WebSockets,
  }).configureLogging(signalR.LogLevel.None).build();
  const own = connect('OWN');
  const other = connect('OTHER');
  const supervisor = connect('SUPERVISOR');
  const admin = connect('ADMIN');
  const noticeUrl = new URL('/hubs/notifications', url).href;
  const ownNotices = connect('OWN', noticeUrl);
  const otherNotices = connect('OTHER', noticeUrl);
  const anonymousNotices = connect('NO_TOKEN', noticeUrl);
  try {
    let ownSignal = 0;
    let legacySignal = 0;
    let otherSignal = 0;
    ownNotices.on('NotificationsChanged', () => ownSignal++);
    otherNotices.on('NotificationsChanged', () => otherSignal++);
    own.on('NotificationsChanged', () => legacySignal++);
    await assert.rejects(anonymousNotices.start());
    await Promise.all([own.start(), other.start(), supervisor.start(), admin.start(), ownNotices.start(), otherNotices.start()]);

    await new Promise(resolve => setTimeout(resolve, 3500));
    ownSignal = otherSignal = legacySignal = 0;
    const queued = await fetch(new URL('/api/v1/notifications', url), {
      method: 'POST', headers: { 'Content-Type': 'application/json', Authorization: 'Bearer ' + process.env.ADMIN },
      body: JSON.stringify({ requestId: require('node:crypto').randomUUID(), type: 0,
        title: 'Targeted fixture', message: 'Tracking channel refresh', userId: process.env.OWN_ID }),
    });
    assert.equal(queued.status, 200);
    for (let attempt = 0; attempt < 30 && (ownSignal === 0 || legacySignal === 0); attempt++) {
      await new Promise(resolve => setTimeout(resolve, 200));
    }
    assert.equal(ownSignal, 1);
    assert.equal(legacySignal, 1);
    assert.equal(otherSignal, 0);
    await supervisor.stop();
    await supervisor.start();
    const points = await supervisor.invoke('GetTrackedLocations');
    assert.equal(points[0].zoneName, 'SHARED');
    const snapshot = points.map(point => point.visitorId);
    assert.deepEqual(snapshot, [process.env.OWN_ID]);
    assert.deepEqual((await own.invoke('GetTrackedLocations')).map(point => point.visitorId), [process.env.OWN_ID]);
    const full = (await admin.invoke('GetTrackedLocations')).map(point => point.visitorId);
    assert.deepEqual(new Set(full), new Set([process.env.OWN_ID, process.env.OTHER_ID]));
    const response = await fetch(new URL('/api/v1/teams/' + process.env.OWN_TEAM, url), {
      method: 'PUT', headers: { 'Content-Type': 'application/json', Authorization: 'Bearer ' + process.env.ADMIN },
      body: JSON.stringify({name:'TEAM-OWN',code:'TEAM-OWN',isActive:false}),
    });
    assert.equal(response.status, 200);
    assert.deepEqual(await supervisor.invoke('GetTrackedLocations'), []);
    console.log('Live SignalR snapshots respected team scope and immediate team deactivation.');
  } finally {
    await Promise.all([own.stop(), other.stop(), supervisor.stop(), admin.stop(), ownNotices.stop(), otherNotices.stop(), anonymousNotices.stop()]);
  }
})().catch((error) => { console.error(error.message); process.exitCode = 1; });
""", text=True, timeout=35)
    result.check_returncode()

    check(200, api_request('POST', '/shifts/end', token=own_bearer))
    check(404, api_request('POST', '/shifts/end', token=own_bearer))
    check(409, location(own_bearer, 4, datetime.now(timezone.utc)))
    wait_for(lambda: not docker('exec', valkey, 'valkey-cli', 'GET', f'visitor:{own_visitor}:location'))
    assert {row['visitorId'] for row in check(200, api_request('GET', '/tracking/locations'))} == {other_visitor}
    print('Closed shifts immediately disappeared from snapshots and were removed from Valkey.', flush=True)

    check(401, api_request('GET', '/settings', token=None))
    check(403, api_request('GET', '/settings', token=supervisor))
    defaults = check(200, api_request('GET', '/settings'))
    assert (defaults['shiftReminderMinutes'], defaults['trackingDisconnectedMinutes']) == (15, 5)
    check(400, api_request('PUT', '/settings', {**defaults, 'shiftReminderMinutes': 121}))
    proposed = {**defaults, 'shiftReminderMinutes': 30, 'trackingDisconnectedMinutes': 1}
    check(403, api_request('PUT', '/settings', proposed, token=own_bearer))
    choices = [proposed, {**proposed, 'shiftReminderMinutes': 32}]
    with concurrent.futures.ThreadPoolExecutor(2) as pool:
        updates = list(pool.map(lambda value: api_request('PUT', '/settings', value), choices))
    assert sorted(result[0] for result in updates) == [200, 409], updates
    settings = check(200, next(result for result in updates if result[0] == 200))
    assert settings['revision'] != defaults['revision']
    assert check(200, api_request('GET', '/settings')) == settings
    assert check(200, api_request('PUT', '/settings', settings)) == settings
    audit = check(200, api_request('GET', '/audit-logs'))
    changes = [event for event in audit['items'] if event['action'] == 'settings_updated']
    assert len(changes) == 1 and 'trackingDisconnected:5->1' in changes[0]['detail'], changes

    starts = datetime.now(timezone.utc) + timedelta(minutes=20)
    check(200, api_request('POST', '/shift-schedules', {'visitorId': own_visitor, 'startsAt': starts.isoformat(),
        'endsAt': (starts + timedelta(hours=6)).isoformat()}))
    docker('exec', postgres, 'psql', '-XAt', '-U', 'smoke', '-d', 'smoke', '-c',
           '''UPDATE "WorkShifts" SET "LatestReceivedAt" = CURRENT_TIMESTAMP - interval '3 minutes' WHERE "EndedAt" IS NULL''')
    def has_alert(token, alert):
        return alert in {row['type'] for row in check(200, api_request('GET', '/notifications', token=token))['items']}
    wait_for(lambda: has_alert(own_bearer, 'ShiftReminder') and has_alert(other_supervisor_token, 'TrackingDisconnected'), attempts=265)
    assert not has_alert(supervisor, 'TrackingDisconnected')
    print('Scoped schedules, settings authorization, concurrent edits, audit and configured alert timing passed.', flush=True)

    before = docker('exec', postgres, 'psql', '-XAt', '-U', 'smoke', '-d', 'smoke', '-c',
                    'SELECT count(*) FROM "PlannedVisits"')
    docker('exec', postgres, 'pg_dump', '-Fc', '-U', 'smoke', '-f', '/tmp/visitor-fixture.dump', 'smoke')
    docker('exec', postgres, 'createdb', '-U', 'smoke', '-T', 'template0', 'recovery')
    docker('exec', postgres, 'pg_restore', '--exit-on-error', '-U', 'smoke', '-d', 'recovery', '/tmp/visitor-fixture.dump')
    after = docker('exec', postgres, 'psql', '-XAt', '-U', 'smoke', '-d', 'recovery', '-c',
                   'SELECT count(*) FROM "PlannedVisits"')
    assert before == after == '3'
    assert 'POSTGIS' in docker('exec', postgres, 'psql', '-XAt', '-U', 'smoke', '-d', 'recovery', '-c',
                               'SELECT PostGIS_Full_Version()')
    print('The disposable database dump restored visit rows and the PostGIS extension.', flush=True)

finally:
    for process in reversed(processes):
        if process.poll() is None:
            process.terminate()
            process.wait(timeout=10)
    for ident in reversed(containers):
        docker('stop', '--time', '2', ident)
    for directory in temporary_dirs:
        directory.cleanup()
