import type {Frame, Page} from 'playwright';
import type {Demo, DemoPreparation} from '../../../tools/capture/config';
import {openSplit} from '../../../tools/capture/split';

const subscription = 'subscription { root { status boiler { temperature targetTemperature } } }';
// Nitro's footer reports the blocked status check as "Offline" with an error count, which is not about the sample.
const hideNitroFooter = '#root > div > div[role="section"]:has([class*="StyledFooterInfo"]) { display: none !important; }';

/** Builds the GraphQL schema and the OpenAPI document, which the dashboard does on the first request, so both pages load at once. */
export const prepare: DemoPreparation = async ({baseUrls}) => {
  const dashboard = baseUrls.dashboard;
  await fetch(`${dashboard}/graphql`, {method: 'POST', headers: {'Content-Type': 'application/json'}, body: JSON.stringify({query: '{ __typename }'})});
  await fetch(`${dashboard}/swagger/v1/swagger.json`);
};

const demo: Demo = async (page, {baseUrls, mark}) => {
  const dashboard = baseUrls.dashboard;
  // Both pages work offline; Nitro's only outside call is a status check, which must not leave the machine.
  await page.route('**/*', route => (isLocal(route.request().url()) ? route.continue() : route.abort()));

  const halves = openSplit(page, `${dashboard}/swagger`, `${dashboard}/graphql/`);
  await Promise.all([
    markLiveWhen(page, 'left', '.opblock-summary'),
    markLiveWhen(page, 'right', 'button:has-text("Create Document")', hideNitroFooter),
  ]);
  const {left, right} = await halves;

  await startSubscription(page, right);
  await right.waitForFunction(() => /"temperature":\s*\d/.test(document.body.innerText));
  // The editors repaint once when the first event arrives; the mark waits until both show their text again.
  await page.waitForTimeout(250);
  mark('subscribed');
  // Holds on the stream, which the video narrates over before it turns to Swagger UI.
  await page.waitForTimeout(6000);

  const get = left.locator('.opblock-get').first();
  await get.locator('.opblock-summary').click();
  await get.getByRole('button', {name: 'Try it out'}).click();
  await page.waitForTimeout(150);
  await get.getByRole('button', {name: 'Execute'}).click();
  const getResponse = get.locator('.live-responses-table .response-col_description pre').first();
  await getResponse.waitFor();
  await scrollTo(left, '.opblock-get .live-responses-table', 'start');
  mark('get');
  await page.waitForTimeout(3500);

  // Collapse GET so the POST operation sits right below it.
  mark('post');
  await get.locator('.opblock-summary').click();
  const post = left.locator('.opblock-post').first();
  await post.locator('.opblock-summary').click();
  await scrollTo(left, '.opblock-post', 'start');
  await post.getByRole('button', {name: 'Try it out'}).click();
  const body = post.locator('textarea.body-param__text');
  await body.fill('');
  await body.pressSequentially('{"boiler.targetTemperature": 95}', {delay: 12});
  mark('post-open');

  // Holds on the filled body, then raises the target while the boiler still climbs, so the subscription keeps
  // climbing to the new target for long enough to watch.
  await page.waitForTimeout(2500);
  const temperature = await waitForTemperature(dashboard, 45);
  if (temperature > 65) {
    console.warn(`full-stack: the target is raised at ${temperature} °C, later than the 45 to 65 °C the video expects`);
  }
  await post.getByRole('button', {name: 'Execute'}).click();
  mark('execute-95');
  await post.locator('.live-responses-table .response-col_status').first().waitFor();
  await scrollTo(left, '.opblock-post .live-responses-table', 'center');

  // The editor renders spaces as non-breaking spaces, which \s matches.
  await right.waitForFunction(() => /"status":\s*"Ready"/.test(document.body.innerText), null, {timeout: 60_000});
  mark('ready-95');
  await page.waitForTimeout(2500);

  await scrollTo(left, '.opblock-post', 'start');
  await page.waitForTimeout(300);
  await body.fill('');
  await body.pressSequentially('{"boiler.targetTemperature": 120}', {delay: 12});
  await page.waitForTimeout(300);
  mark('execute-120');
  await post.getByRole('button', {name: 'Execute'}).click();
  await post.locator('.live-responses-table .response-col_status', {hasText: '400'}).first().waitFor();
  await scrollTo(left, '.opblock-post .live-responses-table .response-col_description', 'start');
  mark('rejected');
  // Hold on the end state so the clip ends on the rejection.
  await page.waitForTimeout(4500);
};

export default demo;

function isLocal(url: string): boolean {
  const {protocol, hostname} = new URL(url);
  const network = protocol.startsWith('http') || protocol.startsWith('ws');
  return !network || hostname === 'localhost';
}

/** Sets the flag `openSplit` waits for once a page that does not set it shows its first element, after adding the style. */
async function markLiveWhen(page: Page, name: string, selector: string, style?: string): Promise<void> {
  let frame = page.frame({name});
  while (!frame || frame.url() === 'about:blank') {
    await page.waitForTimeout(50);
    frame = page.frame({name});
  }
  await frame.locator(selector).first().waitFor({timeout: 30_000});
  if (style) {
    await frame.addStyleTag({content: style});
  }
  await frame.evaluate(() => (document.body.dataset.live = 'true'));
}

async function startSubscription(page: Page, nitro: Frame): Promise<void> {
  await nitro.getByRole('button', {name: 'Create Document'}).click();
  const editor = nitro.locator('.monaco-editor').first();
  await editor.waitFor();
  await editor.click();
  await page.keyboard.press('Control+A');
  await page.keyboard.press('Delete');
  // Typed text would get auto-closed braces from the editor.
  await page.keyboard.insertText(subscription);
  await page.keyboard.press('Escape');
  await nitro.getByRole('button', {name: 'Format Document'}).click();
  await widenResponse(page, nitro);
  await nitro.getByRole('button', {name: 'Run Operation'}).click();
  // Moves the pointer off the button so its tooltip does not cover the query.
  await page.mouse.move(page.viewportSize()!.width - 40, page.viewportSize()!.height / 2);
}

/** Drags the divider between the request and response editors to the left, so the response lines fit. */
async function widenResponse(page: Page, nitro: Frame): Promise<void> {
  await nitro.evaluate(() => {
    const dividers = Array.from(document.querySelectorAll<HTMLElement>('div'))
      .filter(element => getComputedStyle(element).cursor === 'ew-resize' && element.getBoundingClientRect().height > 0);
    const divider = dividers.reduce((right, element) => (element.getBoundingClientRect().x > right.getBoundingClientRect().x ? element : right));
    divider.dataset.demoDivider = 'true';
  });
  const box = (await nitro.locator('[data-demo-divider]').boundingBox())!;
  const x = box.x + box.width / 2;
  const y = box.y + box.height / 3;
  await page.mouse.move(x, y);
  await page.mouse.down();
  await page.mouse.move(x - 50, y, {steps: 5});
  await page.mouse.up();
}

async function scrollTo(frame: Frame, selector: string, block: 'start' | 'center'): Promise<void> {
  await frame.locator(selector).first().evaluate((element, position) => element.scrollIntoView({behavior: 'smooth', block: position}), block);
  await frame.waitForTimeout(400);
}

/** Waits until the boiler reaches the temperature and returns the temperature it has then. */
async function waitForTemperature(dashboard: string, minimum: number): Promise<number> {
  for (;;) {
    const machine = (await (await fetch(`${dashboard}/api/machine`)).json()) as {boiler: {temperature: number}};
    if (machine.boiler.temperature >= minimum) {
      return machine.boiler.temperature;
    }
    await new Promise(resolve => setTimeout(resolve, 100));
  }
}
