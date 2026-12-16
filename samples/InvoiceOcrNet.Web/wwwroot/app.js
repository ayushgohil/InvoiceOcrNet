import { icon } from "./icons.js";
import { headers, columns, fieldType, newDraft, csv } from "./draft.js";

const $ = id => document.getElementById(id);
const source = document.querySelector(".source");
const data = document.querySelector(".data");
const items = document.querySelector(".items");
const money = new Intl.NumberFormat("en-IN", { minimumFractionDigits: 2, maximumFractionDigits: 4 });
const amount = value => value == null ? "—" : money.format(value);
const maxBytes = 10 * 1024 * 1024;
let original, draft, baseline, fileUrl;
let request, zoom = 100, editing, pending;
let lineNumbers = []; // Map edited rows back to one-based OCR line numbers.

function error(message) {
  $("error").textContent = message;
  $("error").hidden = !message;
}

function jsonText() {
  return JSON.stringify({ invoice: draft, originalExtraction: original }, null, 2);
}

function dirty() {
  return Boolean(draft) && JSON.stringify(draft) !== baseline;
}

function updated() {
  $("revert").hidden = !dirty();
  $("sum").textContent = draft.grandTotal == null ? "—" : "₹" + amount(draft.grandTotal);
  if (!$("jsonView").hidden) $("json").textContent = jsonText();
}

function showJson(show) {
  $("fieldsTab").setAttribute("aria-pressed", String(!show));
  $("jsonTab").setAttribute("aria-pressed", String(show));
  $("fieldsView").hidden = show || !draft;
  $("jsonView").hidden = !show;
  if (show) $("json").textContent = jsonText();
}

function field(key, title, record, line = null) {
  const label = document.createElement("label");
  const caption = document.createElement("span");
  caption.className = "field-name";
  caption.textContent = title;
  const badge = document.createElement("span");
  caption.append(badge);
  const input = document.createElement("input");
  input.type = fieldType(key);
  input.name = key;
  input.setAttribute("aria-label", title);
  input.autocomplete = "off";
  input.placeholder = "—";
  if (input.type === "number") input.step = "any";
  if (key === "description") input.required = true;
  input.value = record[key] ?? "";
  const previous = line === null ? original : original.lineItems[line - 1];
  const match = c => c.field === key && c.line === line;
  const confidence = original.confidence.find(match);
  const flagged = original.warnings.some(match);
  const low = original.warnings.some(w => match(w) && w.code === "LOW_CONFIDENCE");

  function indicate() {
    const changed = !previous || record[key] !== previous[key];
    label.classList.toggle("flag", flagged && !changed);
    badge.className = "score" + (changed ? " changed" : low ? " low" : "");
    badge.hidden = !changed && !confidence;
    badge.textContent = changed ? "Edited" : confidence ? Math.round(confidence.score * 100) + "%" : "";
    badge.title = changed ? "Manually edited" : "Original OCR confidence";
  }

  input.oninput = () => {
    record[key] = input.value === "" ? null : input.type === "number" ? input.valueAsNumber : input.value;
    indicate();
    if (line === null) updated();
  };
  indicate();
  label.append(caption, input);
  return label;
}

function renderWarnings() {
  const warnings = original.warnings;
  $("issues").hidden = !warnings.length;
  $("issues").open = false;
  $("count").textContent = warnings.length === 1 ? warnings[0].message :
    warnings.length + " warnings in original extraction";
  $("warnings").replaceChildren();
  for (const warning of warnings) {
    const index = lineNumbers.indexOf(warning.line);
    const target = warning.line ? index >= 0 && warning.field in columns : warning.field in headers;
    const el = document.createElement(target ? "button" : "p");
    const name = warning.line ? columns[warning.field] : headers[warning.field];
    el.textContent = (warning.line ? "Original row " + warning.line + " · " : "") +
      (warnings.length === 1 ? name || warning.code : warning.message);
    if (target) el.onclick = () => {
      if (warning.line) editLine(index);
      const parent = $(warning.line ? "lineFields" : "fields");
      parent.querySelector('input[name="' + warning.field + '"]')?.focus();
    };
    $("warnings").append(el);
  }
}

function renderLines() {
  $("lines").replaceChildren();
  $("itemCount").textContent = draft.lineItems.length;
  draft.lineItems.forEach((line, index) => {
    const row = $("lines").insertRow();
    for (const value of [line.description, line.batch, line.expiry, line.quantity,
      amount(line.unitRate), line.taxPercent == null ? null : line.taxPercent + "%", amount(line.amount)]) {
      row.insertCell().textContent = value ?? "—";
    }
    const edit = document.createElement("button");
    edit.className = "square";
    edit.title = "Edit item " + (index + 1);
    edit.setAttribute("aria-label", edit.title);
    const pen = document.createElement("span");
    icon(pen, "edit");
    edit.append(pen);
    edit.onclick = () => editLine(index);
    row.insertCell().append(edit);
  });
  renderWarnings();
  updated();
}

function editLine(index) {
  editing = index;
  const existing = draft.lineItems[index];
  pending = existing ? { ...existing } : Object.fromEntries(Object.keys(columns).map(k => [k, null]));
  $("itemTitle").textContent = existing ? "Edit item " + (index + 1) : "Add item";
  $("remove").hidden = !existing;
  $("lineFields").replaceChildren(...Object.entries(columns).map(([key, title]) =>
    field(key, title, pending, lineNumbers[index] ?? 0)));
  $("itemDialog").showModal();
  $("itemDialog").scrollTop = 0;
}

$("editor").onsubmit = event => {
  event.preventDefault();
  if (!pending.description?.trim()) {
    $("editor").elements.description.focus();
    return;
  }
  if (editing === draft.lineItems.length) lineNumbers.push(0);
  draft.lineItems[editing] = pending;
  $("itemDialog").close();
  renderLines();
};
$("remove").onclick = () => {
  draft.lineItems.splice(editing, 1);
  lineNumbers.splice(editing, 1);
  $("itemDialog").close();
  renderLines();
};
$("add").onclick = () => editLine(draft.lineItems.length);

function resetDraft() {
  draft = newDraft(original);
  baseline = JSON.stringify(draft);
  lineNumbers = draft.lineItems.map((_, i) => i + 1);
  $("fields").replaceChildren(...Object.entries(headers).map(([key, title]) => field(key, title, draft)));
  showJson(false);
  renderLines();
}

function setZoom(value) {
  zoom = Math.max(50, Math.min(300, value));
  $("image").style.width = zoom + "%";
  $("zoom").textContent = zoom + "%";
  $("minus").disabled = zoom === 50;
  $("plus").disabled = zoom === 300;
  if (zoom === 100) $("paper").scrollTo(0, 0);
}

function expand(expanded) {
  source.classList.toggle("expanded", expanded);
  const title = expanded ? "Close preview" : "Expand preview";
  $("expand").title = title;
  $("expand").setAttribute("aria-label", title);
  icon($("expand").firstElementChild, expanded ? "close" : "expand");
}

function preview(file, sample) {
  if (fileUrl) URL.revokeObjectURL(fileUrl);
  fileUrl = URL.createObjectURL(file);
  $("filename").textContent = file.name;
  $("sampleTag").hidden = !sample;
  $("openFile").href = fileUrl;
  $("openFile").hidden = $("expand").hidden = false;
  const pdf = file.type === "application/pdf";
  $("zoomTools").hidden = $("paper").hidden = $("image").hidden = pdf;
  $("pdf").hidden = !pdf;
  $("pdf").src = pdf ? fileUrl : "about:blank";
  if (pdf) $("image").removeAttribute("src");
  else $("image").src = fileUrl;
  setZoom(100);
}

async function read(file) {
  $("uploadDialog").close();
  if (file && (!file.size || file.size > maxBytes)) {
    error("Choose a nonempty invoice up to 10 MiB.");
    return;
  }
  if (dirty() && !confirm("Replace this invoice and discard your edits?")) return;
  const sample = !file;
  if (request) return;
  const controller = new AbortController();
  request = controller;
  const signal = controller.signal;
  error("");
  $("status").hidden = false;
  $("cancel").hidden = document.querySelector(".spinner").hidden = false;
  $("upload").disabled = true;
  $("progress").textContent = sample ? "Reading sample invoice…" : "Extracting invoice…";
  $("fieldsView").hidden = $("jsonView").hidden = items.hidden = $("meta").hidden = true;
  for (const id of ["jsonTab", "fieldsTab", "export", "revert"]) $(id).disabled = true;
  data.setAttribute("aria-busy", "true");
  try {
    if (sample) {
      const response = await fetch("/api/sample", { signal });
      if (!response.ok) throw new Error("Sample unavailable. Upload an invoice to begin.");
      file = new File([await response.blob()], "pharmacy-invoice.png", { type: "image/png" });
    }
    const form = new FormData();
    form.append("file", file);
    const result = await fetch("/api/invoices/extract", { method: "POST", body: form, signal });
    if (!result.ok) {
      const problem = await result.json().catch(() => ({}));
      throw new Error(problem.detail || "Could not process the file (HTTP " + result.status + ").");
    }
    const extracted = await result.json();
    const bytes = new Uint8Array(await file.slice(0, 5).arrayBuffer());
    signal.throwIfAborted();
    const type = bytes[0] === 37 ? "application/pdf" : bytes[0] === 137 ? "image/png" : "image/jpeg";
    preview(new File([file], file.name, { type }), sample);
    original = extracted;
    resetDraft();
  } catch (ex) {
    if (!signal.aborted) error(ex.message + (draft ? " Your previous invoice is still open." : ""));
    showJson(false);
  } finally {
    if (controller === request) {
      request = null;
      $("upload").disabled = false;
      $("cancel").hidden = document.querySelector(".spinner").hidden = true;
      data.setAttribute("aria-busy", "false");
      $("status").hidden = Boolean(draft);
      if (!draft) $("progress").textContent = "Upload an invoice to start.";
      items.hidden = $("meta").hidden = !draft;
      for (const id of ["jsonTab", "fieldsTab", "export", "revert"]) $(id).disabled = !draft;
    }
  }
}

function exportMenu(show) {
  $("choices").hidden = !show;
  $("export").setAttribute("aria-expanded", String(show));
}

function download(format) {
  const invalid = $("fields").querySelector("input:invalid");
  if (invalid) {
    showJson(false);
    invalid.reportValidity();
    return;
  }
  const json = format === "json";
  const content = json ? jsonText() : csv(draft.lineItems);
  const url = URL.createObjectURL(new Blob([content], { type: json ? "application/json" : "text/csv;charset=utf-8" }));
  const a = document.createElement("a");
  a.download = (json ? "invoice" : "line-items") + "." + format;
  a.href = url;
  a.click();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
  exportMenu(false);
}

$("cancel").onclick = () => request?.abort();
$("jsonSave").onclick = () => download("json");
$("csvSave").onclick = () => download("csv");
$("export").onclick = () => exportMenu($("choices").hidden);
$("fieldsTab").onclick = () => showJson(false);
$("jsonTab").onclick = () => showJson(true);
$("revert").onclick = () => { if (confirm("Reset all edits to the original extraction?")) resetDraft(); };
$("copy").onclick = async () => {
  try {
    await navigator.clipboard.writeText(jsonText());
    $("copy").textContent = "Copied";
  } catch {
    $("copy").textContent = "Select JSON to copy";
  }
  setTimeout(() => $("copy").textContent = "Copy JSON", 2000);
};
$("minus").onclick = () => setZoom(zoom - 25);
$("plus").onclick = () => setZoom(zoom + 25);
$("fit").onclick = () => setZoom(100);
$("expand").onclick = () => expand(!source.classList.contains("expanded"));
$("upload").onclick = () => $("uploadDialog").showModal();
$("browse").onclick = () => $("file").click();
$("sample").onclick = () => read();
$("file").onchange = event => {
  const file = event.target.files[0];
  event.target.value = "";
  if (file) read(file);
};
$("api").onclick = () => {
  $("curl").textContent = 'curl -F "file=@invoice.png" ' + location.origin + "/api/invoices/extract";
  $("guide").showModal();
};
document.querySelectorAll("[data-close]").forEach(button =>
  button.onclick = () => button.closest("dialog").close());
document.addEventListener("click", event => {
  if (!event.target.closest(".menu")) exportMenu(false);
});
document.addEventListener("keydown", event => {
  if (event.key === "Escape") {
    exportMenu(false);
    if (source.classList.contains("expanded")) expand(false);
  }
});
for (const target of [$("stage"), $("browse")]) {
  target.ondragover = event => {
    event.preventDefault();
    if (target === $("stage")) $("drop").hidden = false;
  };
  target.ondragleave = () => $("drop").hidden = true;
  target.ondrop = event => {
    event.preventDefault();
    $("drop").hidden = true;
    const files = event.dataTransfer.files;
    if (files.length === 1) read(files[0]);
    else {
      $("uploadDialog").close();
      error("Choose one invoice at a time.");
    }
  };
}
read();
