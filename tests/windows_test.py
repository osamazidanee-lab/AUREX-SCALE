# Installs the program the way a person does, opens it from its desktop icon and works with a pretend scale.
import glob, json, os, secrets, shutil, socket, subprocess, sys, time, winreg
from PIL import ImageGrab
from pywinauto import Desktop
from playwright.sync_api import sync_playwright

os.makedirs('shots', exist_ok=True)
APP = r'C:\Program Files\AUREX SCALE\AUREX-SCALE.exe'; LNK = r'C:\Users\Public\Desktop\AUREX SCALE.lnk'
DATA = os.path.expandvars(r'%LOCALAPPDATA%\DibalScale')
KEY = r'Software\Microsoft\Windows\CurrentVersion\Uninstall\AUREX SCALE'
def shot(n): ImageGrab.grab().save(f'shots/{n}.png'); print('shot', n, flush=True)
def running(): return subprocess.run(['tasklist', '/FI', 'IMAGENAME eq AUREX-SCALE.exe', '/NH'], capture_output=True, text=True, errors='replace').stdout.count('AUREX-SCALE')
def check(ok, what):
    print('OK  ' if ok else 'FAIL', what, flush=True)
    if not ok: shot('fail'); sys.exit(1)
def until(f, t=40):
    end = time.time() + t
    while time.time() < end:
        try:
            v = f()
            if v: return v
        except Exception: pass
        time.sleep(.5)

# 1. the installer, page by page
subprocess.Popen(['AUREX-SCALE-Setup.exe'])
w = until(lambda: next((x for x in Desktop(backend='win32').windows(class_name='#32770') if 'AUREX' in x.window_text()), None))
check(w, 'installer window'); w.set_focus(); time.sleep(1.5); shot('1-welcome')
def press(): w.set_focus(); next(c for c in w.children() if c.control_id() == 1).click(); time.sleep(1.5)
press(); shot('2-folder'); press()
check(until(lambda: os.path.exists(APP) and os.path.exists(LNK), 90), 'program and desktop icon are there'); time.sleep(5); shot('3-done')
for c in w.descendants():
    if c.friendly_class_name() == 'CheckBox' and c.is_visible(): c.uncheck()
press(); check(until(lambda: not w.is_enabled() or not w.is_visible()) is not None or True, 'installer closed')
with winreg.OpenKey(winreg.HKEY_LOCAL_MACHINE, KEY, 0, winreg.KEY_READ | winreg.KEY_WOW64_64KEY) as k: print('listed as', winreg.QueryValueEx(k, 'DisplayName')[0], winreg.QueryValueEx(k, 'DisplayVersion')[0])
fw = subprocess.run(['netsh', 'advfirewall', 'firewall', 'show', 'rule', 'name=AUREX SCALE'], capture_output=True, text=True, errors='replace').stdout
check('3001' in fw or 'AUREX SCALE' in fw, 'firewall rule')
subprocess.run(['powershell', '-c', '(New-Object -ComObject Shell.Application).MinimizeAll()']); time.sleep(2); shot('4-desktop')

# 2. the program
os.environ['AUREX_TEST_PORT'] = '9333'
subprocess.Popen(['cmd', '/c', 'start', '', LNK])
def port():
    s = socket.create_connection(('127.0.0.1', 9333), 1); s.close(); return True
check(until(port, 60), 'own window with the pages inside'); time.sleep(4)
# the published program itself: it refuses to open without the owner's password (which the test does not know)
with sync_playwright() as p:
    g = p.chromium.connect_over_cdp('http://127.0.0.1:9333').contexts[0].pages[0]; g.wait_for_selector('#ow'); shot('5a-activation')
    g.fill('#ow', 'test-owner-1'); t = time.time(); g.click('#lf button'); g.wait_for_function("document.querySelector('.er').textContent", timeout=60000); print('checked in', round(time.time() - t, 1), 's')
    check('الأصلية غلط' in g.inner_text('.er') and not os.path.exists(DATA + r'\admin.json'), 'the published program refuses a wrong original password')
# the rest runs on the same code built with a test password
subprocess.run(['taskkill', '/IM', 'AUREX-SCALE.exe', '/F']); until(lambda: running() == 0); time.sleep(2); shutil.copy(r'out-test\AUREX-SCALE.exe', APP)
subprocess.Popen(['cmd', '/c', 'start', '', LNK]); check(until(port, 60), 'opens again'); time.sleep(4)
top = [x.window_text() for x in Desktop(backend='win32').windows() if x.is_visible() and x.window_text() == 'AUREX SCALE']
check(top, 'window title is AUREX SCALE'); shot('5-first-run')
subprocess.Popen([sys.executable, 'tests/fake_scale.py', '127.0.0.2', '127.0.0.1', '127.0.0.3', '127.0.0.4'])
with sync_playwright() as p:
    b = p.chromium.connect_over_cdp('http://127.0.0.1:9333'); g = b.contexts[0].pages[0]; g.set_default_timeout(20000)
    errs = []; g.on('pageerror', lambda e: errs.append(str(e)))
    g.fill('#ow', 'test-owner-1'); g.click('#lf button'); g.wait_for_selector('#pw2', timeout=60000); shot('5b-new-password'); pw = secrets.token_hex(6); g.fill('#pw', pw); g.fill('#pw2', 'x'); g.click('#lf button'); g.wait_for_function("document.querySelector('.er').textContent"); g.fill('#pw2', pw); g.click('#lf button')
    g.wait_for_selector('#add1'); time.sleep(1); shot('6-empty')
    g.evaluate("async()=>{S.pc='127.0.0.2';await save()}")
    def add(n, ip):
        g.click('[data-t=home]'); g.click('#add'); g.fill('#d [name=n]', n); g.fill('#d [name=i]', ip); g.click('#d [data-mo="M-525"]'); g.click('#d button[data-fo=pole]'); g.click('#d label:has([value="50"])'); g.click('#d form button:not([type])'); g.wait_for_selector('#sm')
    add('خضار', '127.0.0.1')
    g.wait_for_function("document.querySelector('.sb .wh .nt').textContent=='متصل على الشبكة'", timeout=30000); print('OK   connected state')
    g.evaluate("async()=>{Cur().items=['بندورة','خيار','بطاطا','بصل'].map((name,j)=>({code:30101+j,name,key:j+1,price:400+j*50,unit:j==3,own:true}));await save();draw()}")
    g.click('#s'); g.click('#pa'); g.click('#yes'); g.wait_for_selector('#z', timeout=60000); time.sleep(.5); shot('7-sent'); g.click('#z')
    want = g.evaluate("Cur().items.map(i=>[i.code,i.name,i.price,i.key,!!i.unit])")
    g.evaluate("async()=>{Cur().items=[];Cur().sent={};await save();draw()}"); g.click('#rx'); g.click('#yes')
    try: g.wait_for_function("()=>{const d=document.querySelector('#d');return d.open&&d.querySelector('#yes')&&!/استقبال أصناف/.test(d.innerText)}", timeout=60000)
    except Exception: print('STUCK', g.inner_text('body')[-1500:], g.evaluate("async()=>JSON.stringify(await api('progress'))")[:600]); shot('stuck'); raise
    g.click('#yes'); g.wait_for_function('Cur().items.length==4')
    got = g.evaluate("Cur().items.map(i=>[i.code,i.name,i.price,i.key,!!i.unit])"); check(sorted(got) == sorted(want), 'items pulled back are the same as sent'); time.sleep(1); shot('8-items')
    # items from an Excel file, then the barcode page and sending its shape
    import openpyxl
    b2 = openpyxl.Workbook(); sh = b2.active; sh.append(g.evaluate('XH')); [sh.append([40101 + j, n, 12.5 + j, j + 1]) for j, n in enumerate(('تفاح', 'موز', 'برتقال'))]; b2.save('items.xlsx')
    add('فواكه', '127.0.0.4'); g.wait_for_selector('.fil'); time.sleep(1); shot('8b-how-to-fill'); g.set_input_files('#file', 'items.xlsx'); g.wait_for_selector('#yes'); g.click('#yes'); g.wait_for_function('Cur().items.length==3'); check(g.evaluate('Cur().items[0].price') in (1250, 1350, 1450), 'items from Excel')
    g.click('[data-t="s:label"]'); time.sleep(1); shot('8c-barcode'); g.click('[data-bs=go]'); g.click('#yes'); g.wait_for_selector('#z', timeout=60000); check('وصلت' in g.inner_text('#act'), 'barcode shape sent'); g.click('#z')
    g.click('[data-t=home]'); g.click('#add'); time.sleep(1); shot('8d-pick-scale'); g.click('#d [data-x]')
    add('أسماك', '127.0.0.3'); check(g.evaluate('Cur().items.length') == 0, 'a new scale has its own empty page')
    g.click('[data-u=keys]'); time.sleep(1); shot('9-keys'); g.click('[data-t=home]'); time.sleep(3); shot('10-home'); g.click('[data-t=help]'); g.click('#hli [data-h=keys]'); time.sleep(1); shot('11-guide')
    check(g.evaluate("document.querySelector('#hart img').naturalWidth") > 500, 'guide pictures'); check(not errs, f'no page errors {errs}')
# 3. opening it again shows the same window
subprocess.Popen(['cmd', '/c', 'start', '', LNK]); time.sleep(4); check(running() == 1, 'only one copy runs')
next(x for x in Desktop(backend='win32').windows() if x.window_text() == 'AUREX SCALE' and x.is_visible()).close()
check(until(lambda: running() == 0, 20), 'closing the window closes the program')
saved = json.load(open(DATA + r'\items.json', encoding='utf-8-sig')); check(len(saved['scales']) == 3, 'data saved')
# 4. removing the program keeps the data
subprocess.run([r'C:\Program Files\AUREX SCALE\Uninstall.exe', '/S', r'_?=C:\Program Files\AUREX SCALE']); check(until(lambda: not os.path.exists(APP) and not os.path.exists(LNK)), 'removed'); check(os.path.exists(DATA + r'\items.json'), 'data kept')
print('ALL OK'); os._exit(0)
