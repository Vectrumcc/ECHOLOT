#!/usr/bin/env node
// The check AccountWay against the real login service, with the pages of the service in a real Chrome: signing up with the six digits,
// playing, a second computer, no connection, signing out.
//   LOGIN_BIN=…/echolot-login TEST_DATABASE_URL=postgres://ADMINISTRATOR:PASSWORD@127.0.0.1:5432/postgres node apps/godot/tools/account.mjs
// Needs psql, the two roles from server/login/setup.sql with the passwords of server/login/README.md, and Chrome (CHROME=…).
// PROGRAM="…/echolot.x86_64" takes a build made with "build.sh Linux test" instead of the project.
// The game calls this file itself in place of a browser, with the link as its only argument.
import crypto from 'node:crypto';
import http from 'node:http';
import net from 'node:net';
import path from 'node:path';
import { execFileSync, spawn } from 'node:child_process';

if (process.env.ECHOLOT_BROWSER) {
  const answer = await fetch(process.env.ECHOLOT_BROWSER, { method: 'POST', body: process.argv[2] });
  if (!answer.ok) console.error(await answer.text());
  process.exit(answer.ok ? 0 : 1);
}

const { LOGIN_BIN: login, TEST_DATABASE_URL: admin } = process.env;
if (!login || !admin) {
  console.log('LOGIN_BIN and TEST_DATABASE_URL are missing, see the head of this file');
  process.exit(2);
}
const { chromium } = (await import('./webscene.mjs')).playwright();
const GAME = path.resolve(import.meta.dirname, '../game'), EMAIL = 'anna@example.com', PASSWORD = 'zehn Fische im Eis';
const database = 'echolot_way_' + crypto.randomBytes(6).toString('hex');

function at(name, user, password) {
  const url = new URL(admin);
  url.pathname = '/' + name;
  if (user) [url.username, url.password] = [user, password];
  return url.href;
}
const sql = (text) => execFileSync('psql', [at('postgres'), '-XAtq', '-v', 'ON_ERROR_STOP=1', '-c', text]);
const freePort = () => new Promise((done) => {
  const server = net.createServer().listen(0, '127.0.0.1', () => {
    const { port } = server.address();
    server.close(() => done(port));
  });
});

let log = '', service, browser, visits = 0, code = 1;
/** Every visit is another computer: the first one signs up, the others sign in. */
async function visit(link) {
  const context = await browser.newContext(), page = await context.newPage();
  await page.goto(link);
  if (visits++ === 0) {
    await page.click('a[href*="sign-up"]');
    await page.fill('#email', EMAIL);
    await page.fill('#password', PASSWORD);
    await page.click('.btn.go');
    await page.waitForSelector('#code');
    await page.fill('#code', /the digits are (\d{6})/.exec(log)[1]);
  } else {
    await page.fill('#email', EMAIL);
    await page.fill('#password', PASSWORD);
  }
  await page.click('.btn.go');
  await page.waitForURL(/^http:\/\/127\.0\.0\.1:\d+\/callback/, { timeout: 20000 });
  const text = await page.innerText('body');
  if (!text.includes('You can go back to the game')) throw new Error('page of the game: ' + text);
  await context.close();
}

try {
  sql(`CREATE DATABASE ${database}`);
  sql(`GRANT CREATE ON DATABASE ${database} TO echolot_owner`);
  const port = await freePort(), url = `http://127.0.0.1:${port}`;
  service = spawn(login, [], {
    env: {
      PUBLIC_URL: url, WEB_URL: 'http://127.0.0.1:4280', PORT: String(port), PASS_SECRET: 'only-for-the-tests-0123456789-0123456789',
      DATABASE_URL: at(database, 'echolot_app', 'test-app'), OWNER_DATABASE_URL: at(database, 'echolot_owner', 'test-owner'),
    },
  });
  for (const stream of [service.stdout, service.stderr]) stream.on('data', (text) => { log += text; });
  for (let i = 0; !/listens on/.test(log); i++) {
    if (i > 200 || service.exitCode !== null) throw new Error('the service does not start: ' + log);
    await new Promise((done) => setTimeout(done, 100));
  }
  browser = await chromium.launch({ executablePath: process.env.CHROME || undefined, channel: process.env.CHROME ? undefined : 'chrome', args: ['--no-sandbox'] });
  const door = http.createServer(async (request, response) => {
    let link = '';
    for await (const part of request) link += part;
    try {
      await visit(link);
      response.end();
    } catch (e) {
      response.writeHead(500).end(String(e));
    }
  });
  await new Promise((done) => door.listen(0, '127.0.0.1', done));
  const [program, ...first] = process.env.PROGRAM ? [process.env.PROGRAM] : ['godot', '--path', GAME];
  const game = spawn(program, [...first, '--headless', '--', '--check', 'AccountWay', '--login', url, '--browser', import.meta.filename], {
    env: { ...process.env, ECHOLOT_BROWSER: `http://127.0.0.1:${door.address().port}` }, stdio: 'inherit',
  });
  code = await new Promise((done) => game.on('exit', done));
  door.close();
  console.log(`${visits} sign-ins with Chrome`);
  if (/@/.test(log.replaceAll('…@example.com', ''))) {
    console.log('the log of the service contains an address');
    code = 1;
  }
} catch (e) {
  console.log(e);
} finally {
  await browser?.close();
  service?.kill();
  sql(`DROP DATABASE IF EXISTS ${database} WITH (FORCE)`);
}
process.exit(code ?? 1);
