// Optional Windows integration test. Feed --verify output into an isolated Edge profile.
// Synthetic events exercise Chromium's File and DataTransfer APIs without sending desktop input.
const { chromium } = require('playwright-core');
const { readFileSync } = require('node:fs');
const path = require('node:path');
const { pathToFileURL } = require('node:url');
const assert = require('node:assert/strict');

async function verify() {
  const output = path.resolve(process.argv[2] || 'artifacts/native');
  const fixture = JSON.parse(readFileSync(path.join(output, 'browser-fixture.json'), 'utf8'));
  const browser = await chromium.launch({ channel: 'msedge', headless: true });
  try {
    const page = await browser.newPage({ offline: true, viewport: { width: 420, height: 790 } });
    const errors = [];
    page.on('pageerror', error => errors.push(error.message));
    page.on('console', message => { if (message.type() === 'error') errors.push(message.text()); });
    page.setDefaultTimeout(6000);
    await page.goto(pathToFileURL(path.join(__dirname, 'receiver.html')).href);

    async function deliver(method, files, text = '') {
      await page.locator('#receiver').evaluate((target, values) => {
        const data = new DataTransfer();
        for (const item of values.files) {
          const bytes = Uint8Array.from(atob(item.bytes), c => c.charCodeAt(0));
          const type = item.name.endsWith('.png') ? 'image/png' : 'text/plain';
          data.items.add(new File([bytes], item.name, { type }));
        }
        if (values.text) data.setData('text/plain', values.text);
        const init = { bubbles: true, cancelable: true };
        if (values.method === 'paste') {
          target.dispatchEvent(new ClipboardEvent('paste', { ...init, clipboardData: data }));
        } else {
          for (const step of ['dragover', 'drop'])
            target.dispatchEvent(new DragEvent(step, { ...init, dataTransfer: data }));
        }
      }, { method, files, text });
    }

    const count = () => page.locator('#attachments > li').count();
    const body = () => page.locator('#description').textContent();
    const normal = text => text.replace(/\r\n/g, '\n');
    await page.check('#reject');
    await deliver('drop', fixture.namesakes);
    assert.equal(await count(), 0);
    assert.match(await page.locator('#status').textContent(), /拒收/);
    await page.uncheck('#reject');
    await deliver('drop', fixture.namesakes);
    assert.deepEqual(await page.locator('.name').allTextContents(), ['操作记录.txt', '操作记录.txt']);
    await page.click('#clear');
    await deliver('paste', [], fixture.text);
    assert.equal(normal(await body()), normal(fixture.text));
    await deliver('drop', fixture.attachments, 'private-path-fallback');
    assert.equal(normal(await body()), normal(fixture.text));
    assert.deepEqual(await page.locator('.name').allTextContents(), fixture.attachments.map(item => item.name));
    assert.deepEqual(await page.locator('.size').allTextContents(),
      fixture.attachments.map(item => Buffer.from(item.bytes, 'base64').length + ' 字节'));
    await deliver('paste', [fixture.attachments[1]]);
    await page.waitForFunction(() => document.querySelectorAll('canvas.thumbnail').length === 3);
    assert.deepEqual(await page.locator('.dimensions').allTextContents(),
      ['680 × 420 px', '560 × 400 px', '680 × 420 px']);
    assert.deepEqual(await page.locator('.source').allTextContents(), ['拖放', '拖放', '拖放', '粘贴']);
    assert.equal(await count(), 4);
    assert.equal(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), true);
    assert.deepEqual(errors, []);
    await page.screenshot({ path: path.join(output, 'receiver.png'), fullPage: true });
    await page.click('#clear');
    assert.equal(await body(), '');
    assert.equal(await count(), 0);
    console.log('PASS: offline Edge', browser.version(), 'refusal, retry, same names, body, attachments, repeated PNG and clear.');
  } finally {
    await browser.close();
  }
}
verify().catch(error => { console.error(error); process.exitCode = 1; });
