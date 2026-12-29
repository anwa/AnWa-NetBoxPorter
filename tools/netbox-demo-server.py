"""A small stand-in for two NetBox instances with invented data, for the pictures of the manual.

It listens on 127.0.0.1 only and works as an HTTPS proxy: a program started with HTTPS_PROXY=http://127.0.0.1:PORT
reaches https://netbox.example.com (the source, with data) and https://netbox-lab.example.com (the target, nearly
empty) here, and nothing leaves the computer. It knows just enough of the REST API for NetBoxPorter.

Usage: python tools/netbox-demo-server.py PORT CERTIFICATE.pem KEY.pem
"""

import json
import ssl
import sys
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.parse import parse_qs, urlsplit

SCHEMA = Path(__file__).parent.parent / 'tests/AnWa.NetBoxPorter.Tests/Fixtures/schema-4.7-subset.json'
VERSION = '4.7.7'
RELATIONS = {
    'region': 'dcim/regions',
    'manufacturer': 'dcim/manufacturers',
    'device_type': 'dcim/device-types',
    'role': 'dcim/device-roles',
    'site': 'dcim/sites',
    'device': 'dcim/devices',
    'primary_ip4': 'ipam/ip-addresses',
}
CHOICES = {'status', 'type', 'face', 'airflow', 'duplex', 'mode', 'subdevice_role', 'weight_unit'}


class Instance:
    """The objects of one NetBox, by endpoint and ID."""

    def __init__(self, host):
        self.host = host
        self.objects = {}

    def add(self, endpoint, **fields):
        rows = self.objects.setdefault(endpoint, {})
        number = max(rows, default=0) + 1
        rows[number] = {'id': number, 'description': '', 'tags': [], 'custom_fields': {}}
        return self.change(endpoint, number, fields)

    def change(self, endpoint, number, fields):
        row = self.objects[endpoint][number]
        for name, value in fields.items():
            if name in RELATIONS and not (name == 'role' and endpoint == 'ipam/ip-addresses'):
                row[name] = value and self.brief(RELATIONS[name], value)
            elif name in CHOICES and value:
                row[name] = {'value': value, 'label': value.capitalize()}
            else:
                row[name] = value
        row['display'] = row.get('name') or row.get('model') or row.get('address')
        row['url'] = f'https://{self.host}/api/{endpoint}/{number}/'
        if row.get('assigned_object_id'):
            row['assigned_object'] = self.brief('dcim/interfaces', row['assigned_object_id'])
        return number

    def brief(self, endpoint, number):
        row = self.objects[endpoint][number]
        names = ('id', 'url', 'display', 'name', 'slug', 'model', 'address', 'manufacturer', 'device')
        return {name: row[name] for name in names if name in row}

    def find(self, endpoint, query):
        def matches(row):
            for name, values in query.items():
                if name in ('id', 'slug', 'name') and str(row.get(name)) not in values:
                    return False
                if name == 'device_id' and str(row['device']['id']) not in values:
                    return False
                if name == 'site':
                    device = row if 'site' in row else self.objects['dcim/devices'][row['device']['id']]
                    if device['site']['slug'] not in values:
                        return False
            return True

        return [row for row in self.objects.get(endpoint, {}).values() if matches(row)]


def fill(source, target):
    for net in (source, target):
        net.add('dcim/regions', name='Europe', slug='europe')
        net.add('dcim/manufacturers', name='Acme Networks', slug='acme-networks')
        net.add('dcim/manufacturers', name='Contoso Systems', slug='contoso-systems')
        net.add('dcim/device-roles', name='Access Switch', slug='access-switch', color='2196f3', vm_role=False)
        net.add('dcim/device-roles', name='Core Router', slug='core-router', color='f44336', vm_role=False)
    source.add('dcim/sites', name='Berlin', slug='berlin', status='active', region=1, facility='DC 1')
    source.add('dcim/sites', name='Hamburg', slug='hamburg', status='active', region=1)
    target.add('dcim/sites', name='Berlin', slug='berlin', status='planned', region=1)

    source.add('dcim/device-types', manufacturer=1, model='AN-2400', slug='an-2400', u_height=1.0, is_full_depth=True)
    source.add('dcim/device-types', manufacturer=2, model='CS-R900', slug='cs-r900', u_height=2.0, is_full_depth=True)
    devices = [('sw-ber-01', 1, 1, 1), ('sw-ber-02', 1, 1, 1), ('rt-ber-01', 2, 2, 1), ('sw-ham-01', 1, 1, 2)]
    for i, (name, kind, role, site) in enumerate(devices, start=1):
        device = source.add('dcim/devices', name=name, device_type=kind, role=role, site=site, status='active')
        ports = [source.add('dcim/interfaces', device=device, name=port, type='1000base-t', enabled=True) for port in ('mgmt0', 'port1', 'port2')]
        address = source.add('ipam/ip-addresses', address=f'192.0.2.{10 + i}/24', status='active',
                             assigned_object_type='dcim.interface', assigned_object_id=ports[0])  # fmt: skip
        source.change('dcim/devices', device, {'primary_ip4': address})


def schema():
    document = json.loads(SCHEMA.read_text(encoding='utf-8'))
    document['info']['version'] = VERSION
    for endpoint in ('dcim/devices', 'dcim/interfaces'):
        parameters = document['paths'][f'/api/{endpoint}/']['get'].setdefault('parameters', [])
        if all(p['name'] != 'site' for p in parameters):
            text = {'type': 'array', 'items': {'type': 'string'}}
            parameters.append({'in': 'query', 'name': 'site', 'schema': text})
    return document


class Handler(BaseHTTPRequestHandler):
    protocol_version = 'HTTP/1.1'
    instance = None

    def do_CONNECT(self):
        self.instance = self.server.instances.get(self.path.split(':')[0])
        if self.instance is None:
            self.send_error(502)
            return
        self.send_response(200)
        self.end_headers()
        self.connection = self.server.tls.wrap_socket(self.connection, server_side=True)
        self.rfile = self.connection.makefile('rb')
        self.wfile = self.connection.makefile('wb', buffering=0)
        self.close_connection = False

    def do_GET(self):
        url = urlsplit(self.path)
        query = parse_qs(url.query)
        path = url.path.removeprefix('/api/').strip('/')
        if path == 'status':
            self.answer({'netbox-version': VERSION, 'netbox-full-version': VERSION, 'python-version': '3.13.7',
                         'django-version': '5.2.9', 'plugins': {}})  # fmt: skip
        elif path == 'authentication-check':
            self.answer({'id': 7, 'username': 'porter', 'groups': [{'name': 'Importers'}], 'permissions': [{'name': 'DCIM write'}]})
        elif path == 'schema':
            self.answer(schema())
        else:
            rows = self.instance.find(path, query)
            offset, limit = (int(query.get(name, [default])[0]) for name, default in (('offset', 0), ('limit', 50)))
            self.answer({'count': len(rows), 'next': None, 'previous': None, 'results': rows[offset : offset + limit]})

    def do_POST(self):
        self.write(201, lambda endpoint, body: self.instance.add(endpoint, **body))

    def do_PATCH(self):
        self.write(200, lambda endpoint, body: self.instance.change(endpoint, body.pop('id'), body))

    def write(self, status, action):
        body = json.loads(self.rfile.read(int(self.headers['Content-Length'])))
        app, name, *number = self.path.removeprefix('/api/').strip('/').split('/')
        endpoint = f'{app}/{name}'
        bodies = body if isinstance(body, list) else [body]
        if number:
            bodies[0]['id'] = int(number[0])
        rows = self.instance.objects.setdefault(endpoint, {})
        rows = [rows[action(endpoint, item)] for item in bodies]
        self.answer(rows if isinstance(body, list) else rows[0], status)

    def answer(self, content, status=200):
        data = json.dumps(content).encode()
        self.send_response(status)
        self.send_header('Content-Type', 'application/json')
        self.send_header('Content-Length', str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def log_message(self, *args):
        pass


def main():
    port, certificate, key = sys.argv[1:]
    server = ThreadingHTTPServer(('127.0.0.1', int(port)), Handler)
    server.tls = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
    server.tls.load_cert_chain(certificate, key)
    server.instances = {host: Instance(host) for host in ('netbox.example.com', 'netbox-lab.example.com')}
    fill(*server.instances.values())
    server.serve_forever()


if __name__ == '__main__':
    main()
