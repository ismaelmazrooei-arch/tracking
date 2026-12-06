import asyncio
import base64
import hashlib
import json
import os
import shutil
import subprocess
import urllib.request

import websockets


async def verify_browser(origin, certificate, directory, debugger_port, username, password, queue_notification):
    browser = os.environ.get('VISITOR_CHROME') or shutil.which('google-chrome') or shutil.which('chromium')
    if not browser:
        raise RuntimeError('Install Chrome or Chromium before running browser verification.')
    public_key = subprocess.check_output(['openssl', 'x509', '-in', str(certificate), '-pubkey', '-noout'])
    der_key = subprocess.check_output(['openssl', 'pkey', '-pubin', '-outform', 'DER'], input=public_key)
    pin = base64.b64encode(hashlib.sha256(der_key).digest()).decode()
    process = subprocess.Popen([browser, '--headless', '--disable-gpu', '--no-first-run',
                                '--remote-debugging-address=127.0.0.1', f'--remote-debugging-port={debugger_port}',
                                f'--user-data-dir={directory / "chrome"}',
                                f'--ignore-certificate-errors-spki-list={pin}', origin],
                               stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    try:
        endpoint = f'http://127.0.0.1:{debugger_port}/json/list'
        for _ in range(50):
            try:
                with urllib.request.urlopen(endpoint, timeout=1) as response:
                    tab = next(page for page in json.load(response) if page['type'] == 'page')
                break
            except (OSError, StopIteration):
                if process.poll() is not None:
                    raise RuntimeError('The headless browser exited before DevTools became available.')
                await asyncio.sleep(.2)
        else:
            raise RuntimeError('Timed out waiting for the local browser DevTools endpoint.')

        async with websockets.connect(tab['webSocketDebuggerUrl']) as connection:
            command = 0

            async def evaluate(expression):
                nonlocal command
                command += 1
                await connection.send(json.dumps({'id': command, 'method': 'Runtime.evaluate',
                                                  'params': {'expression': expression, 'returnByValue': True}}))
                while True:
                    response = json.loads(await asyncio.wait_for(connection.recv(), timeout=5))
                    if response.get('id') == command:
                        result = response.get('result', {})
                        if 'exceptionDetails' in result:
                            raise RuntimeError('A browser fixture action raised a JavaScript exception.')
                        return result.get('result', {}).get('value')

            async def until(expression, label):
                for _ in range(50):
                    if await evaluate(expression):
                        return
                    await asyncio.sleep(.15)
                raise RuntimeError(f'Browser check timed out: {label}')

            async def button(label, selector='button'):
                await evaluate(f'[...document.querySelectorAll({json.dumps(selector)})].find(node => '
                               f'node.textContent.trim() === {json.dumps(label)}).click()')

            await until("Boolean(document.querySelector('#username'))", 'login form')
            for name, value in (('username', username), ('password', password)):
                await evaluate(f"""(() => {{
                  const input = document.getElementById({json.dumps(name)});
                  input.value = {json.dumps(value)};
                  input.dispatchEvent(new Event('input', {{ bubbles: true }}));
                }})()""")
            await button('ورود به پنل')
            await until("Boolean(document.querySelector('app-map #map'))", 'authenticated Leaflet map')
            await button('اعلان‌ها')
            await until("Boolean(document.querySelector('app-notifications-panel summary'))", 'notification center')
            await asyncio.sleep(1)
            queue_notification()
            await until("Boolean(document.querySelector('app-notifications-panel article.unread'))", 'live notification')
            await button('علامت خوانده‌شده', 'app-notifications-panel article button')
            await until("!document.querySelector('app-notifications-panel article.unread')", 'persistent mark as read')
            await button('داشبورد و گزارش‌ها')
            await until("Boolean(document.querySelector('app-reports-panel .kpis dd'))", 'dashboard loaded real KPIs')
            await button('تنظیمات')
            await until("document.querySelector('#shift-reminder')?.value === '15'", 'settings loaded defaults')
            await evaluate("""(() => {
              const input = document.getElementById('shift-reminder');
              input.value = '21';
              input.dispatchEvent(new Event('input', { bubbles: true }));
            })()""")
            await button('ذخیرهٔ تنظیمات')
            await until("document.querySelector('app-settings-panel [role=status]')?.textContent.includes('ذخیره')", 'settings saved')
            await button('دریافت نسخهٔ فعلی')
            await until("document.querySelector('.settings')?.getAttribute('aria-busy') === 'false' && "
                        "document.querySelector('#shift-reminder')?.value === '21'", 'settings persisted')
            await button('مدیریت مشتریان')
            await until("Boolean(document.querySelector('app-customers-panel .customer-link'))", 'customer list')
            await button('Customer browser fixture', 'app-customers-panel .customer-link')
            await until("document.querySelector('app-customer-visit-history')?.textContent.includes('ثبت نشده است')",
                        'customer history from the API')
            await button('خروج')
            await until("Boolean(document.querySelector('#username'))", 'logout')
        print('Headless Chrome passed HTTPS sign-in, live map, notifications, dashboard, settings, customer history and logout.')
    finally:
        if process.poll() is None:
            process.terminate()
            process.wait(timeout=10)
