// Run against a local, running playground. Uses real OCR and Chrome.
const assert = require("node:assert/strict");
const { readFile } = require("node:fs/promises");
const { chromium } = require("playwright-core");

const baseURL = process.env.PLAYGROUND_URL || "http://127.0.0.1:5080";
const endpoint = "/api/invoices/extract";
const fixture = "samples/fixtures/pharmacy-invoice";

async function checkApi(request) {
  const sample = await request.get("/api/sample");
  assert.equal(sample.status(), 200);
  assert.deepEqual(await sample.body(), await readFile(fixture + ".png"));
  const upload = (buffer, name = "sample.png") =>
    request.post(endpoint, { multipart: { file: { name, mimeType: "application/octet-stream", buffer } } });
  assert.equal((await request.post(endpoint, { data: "invoice" })).status(), 415);
  assert.equal((await upload(Buffer.alloc(0))).status(), 400);
  assert.equal((await upload(Buffer.from("not a document"))).status(), 415);
  assert.equal((await upload(Buffer.alloc(10 * 1024 * 1024 + 1))).status(), 413);
  const pdf = await upload(await readFile(fixture + ".pdf"), "sample.pdf");
  assert.equal(pdf.status(), 200);
  assert.equal((await pdf.json()).lineItems.length, 2);
  if (process.env.LONG_PDF) {
    const oversized = await upload(await readFile(process.env.LONG_PDF), "long.pdf");
    assert.equal(oversized.status(), 422);
    assert.match((await oversized.json()).detail, /12 pages/);
  }
  console.log("API checks passed");
}

async function checkReview(page) {
  const errors = [];
  page.on("pageerror", error => errors.push(error.message));
  page.on("dialog", dialog => dialog.accept());
  const click = selector => page.locator(selector).first().click();
  const upload = async file => {
    await click("#upload");
    await page.setInputFiles("#file", file);
    await page.waitForSelector('.data[aria-busy="false"]');
  };

  await page.goto("/");
  await page.waitForSelector("[name=supplierGstin]");
  assert.equal(await page.inputValue("[name=invoiceNumber]"), "INV-1048");
  assert.equal(await page.locator("#lines tr").count(), 2);
  assert.ok(await page.locator("#image").evaluate(img => img.naturalWidth > 0));
  await page.setViewportSize({ width: 390, height: 844 });
  assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth));
  await page.setViewportSize({ width: 1366, height: 840 });
  await click("#api");
  await click("#guide [data-close]");
  await click("#plus");
  assert.equal(await page.textContent("#zoom"), "125%");
  await click("#expand");
  await page.keyboard.press("Escape");
  await click("#fit");

  await click("summary");
  await click("#warnings button");
  await page.fill("[name=supplierGstin]", "24ABCDE1234F1Z6");
  await click("#lines button");
  await page.fill("[name=description]", "Test, item");
  await click("#editor [type=submit]");
  await click("#add");
  await page.fill("[name=description]", "Extra");
  await click("#editor [type=submit]");
  assert.equal(await page.locator("#lines tr").count(), 3);
  await click("#lines tr:last-child button");
  await click("#remove");
  await click("#jsonTab");
  const review = JSON.parse(await page.textContent("#json"));
  assert.equal(review.invoice.lineItems.length, 2);
  assert.equal(review.invoice.supplierGstin, "24ABCDE1234F1Z6");
  assert.equal(review.originalExtraction.supplierGstin, "24ABCDE1234F1Z5");
  assert.equal(review.originalExtraction.warnings[0].code, "GSTIN_CHECKSUM");
  for (const format of ["json", "csv"]) {
    await click("#export");
    const [file] = await Promise.all([page.waitForEvent("download"), click("#" + format + "Save")]);
    const content = await readFile(await file.path(), "utf8");
    if (format === "json") assert.deepEqual(JSON.parse(content), review);
    else assert.ok(content.includes('"Test, item"'));
  }
  await click("#revert");
  await upload({ name: "bad.txt", mimeType: "text/plain", buffer: Buffer.from("invalid") });
  await page.waitForSelector("#error");
  assert.equal(await page.inputValue("[name=supplierGstin]"), "24ABCDE1234F1Z5");
  await upload(fixture + ".png");
  await page.waitForSelector("#sampleTag", { state: "hidden" });
  assert.equal(await page.locator("#lines tr").count(), 2);
  assert.deepEqual(errors, []);
  console.log("Browser checks passed");
}

async function main() {
  const browser = await chromium.launch({ channel: "chrome" });
  try {
    const page = await browser.newPage({ baseURL });
    page.setDefaultTimeout(30000);
    await checkApi(page.request);
    await checkReview(page);
  } finally {
    await browser.close();
  }
}
main().catch(error => {
  console.error(error);
  process.exitCode = 1;
});
