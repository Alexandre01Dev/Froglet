// Run against the published application, including the actual Ribbit frames.
const {chromium} = require(process.env.PLAYWRIGHT_CORE || 'playwright-core');
const {spawn} = require('node:child_process');
const {once} = require('node:events');
const path = require('node:path');
const assert = require('node:assert/strict');

async function test() {
  const app = spawn(process.env.STUDIO_EXE, ['--no-browser', '--port', '0'], {windowsHide:true});
  app.stderr.pipe(process.stderr);
  let browser;
  try {
    const [line] = await once(app.stdout, 'data');
    const url = line.toString().match(/http:\/\/127\.0\.0\.1:\d+/)[0];
    browser = await chromium.launch({headless:true, channel:process.env.CHANNEL});
    const page = await browser.newPage({viewport:{width:1480, height:930}});
    page.setDefaultTimeout(7500);
    const errors = [];
    page.on('pageerror', e => errors.push(e.message));
    page.on('console', m => { if (m.type() === 'error') errors.push(m.text()); });

    await page.goto(url);
    await page.waitForFunction(() => ready.size === 3 && result.froglet?.includes('fun ruby'));
    await page.waitForTimeout(300);
    await page.screenshot({path:path.join(process.env.TEST_OUTPUT, 'studio.png')});
    assert.equal(await page.locator('#inspector button').count(), 16);
    await page.click('#suggestions');
    await page.waitForFunction(() => result.suggestions.some(s => s.label === 'drop'));
    await page.selectOption('#inspector select', '10');
    await page.waitForFunction(() => result.suggestions.some(s => s.label === 'at'));
    await page.click('#links');
    assert.equal(await page.locator('#inspector button').count(), 6);
    await page.locator('#inspector button').first().click();
    const replace = async (pane, text) => {
      await page.frameLocator('#' + pane).locator('body').click({position:{x:105,y:17}});
      await page.keyboard.press('Control+a');
      await page.keyboard.insertText(text);
    };
    await replace('sample', 'drop gem at level 3 chance 25%');
    await page.waitForFunction(() => result.froglet?.includes('fun gem'));
    await page.frameLocator('#output').getByText('gem', {exact:true}).first().waitFor();
    await page.reload();
    await page.waitForFunction(() => ready.size === 3 && result.froglet?.includes('fun gem'));
    await replace('sample', 'drop gem at level');
    await page.waitForFunction(() => result.issues?.[0]?.pane === 'sample');
    assert.equal(await page.isDisabled('#export'), true);
    await replace('grammar', 'language broken {');
    await page.waitForFunction(() => result.issues?.[0]?.pane === 'grammar');
    await page.selectOption('#projects', 'moss');
    await page.waitForFunction(() => result.froglet?.includes('fun card'));
    await page.selectOption('#projects', 'monc');
    await page.waitForFunction(() => result.froglet?.includes('fun doubleValue'));
    await page.click('#new');
    await page.fill('#name', 'greetings');
    await page.fill('#ext', 'hi');
    await page.click('#confirm');
    await page.waitForFunction(() => result.froglet?.includes('Hello, world!'));
    const download = page.waitForEvent('download');
    await page.click('#export');
    await (await download).saveAs(path.join(process.env.TEST_OUTPUT, 'example-hi.zip'));
    const samples = path.join(__dirname, '../../Examples/modular/game');
    await page.setInputFiles('#files', ['drops.fgram','rewards.loot'].map(name => path.join(samples, name)));
    await page.waitForFunction(() => result.froglet?.includes('fun ruby'));
    const invalid = await page.request.post(url + '/export', {data: {filename:'../unsafe', extension:'hi', grammar:'', sample:''}});
    assert.equal(invalid.status(), 400);
    assert.deepEqual(errors, []);
    console.log('Passed Ribbit editing, recovery, persistence, templates, import, export and path validation.');
  } finally {
    await browser?.close();
    app.kill();
  }
}
test().catch(error => { console.error(error); process.exitCode = 1; });
