// Addresses are relative because the page is also served under /simulator/ by the main application.
const $ = id => document.getElementById(id);
const names = { email: "Email", sms: "SMS", http: "HTTP", orders: "Order" };

async function call(method, path, body) {
  const response = await fetch("api/" + path, {
    method,
    headers: body === undefined ? {} : { "Content-Type": "application/json" },
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  const text = await response.text();
  if (!response.ok) {
    let message = `The request failed (${response.status}).`;
    try { message = JSON.parse(text).error ?? message; } catch { /* No JSON body. */ }
    throw new Error(message);
  }
  return text ? JSON.parse(text) : undefined;
}

// Received content is always added as text, never as HTML.
function element(tag, text, ...children) {
  const item = document.createElement(tag);
  item.textContent = text;
  item.append(...children);
  return item;
}

function dateTime(value) {
  const date = new Date(value);
  const two = part => String(part).padStart(2, "0");
  return `${date.getFullYear()}-${two(date.getMonth() + 1)}-${two(date.getDate())} `
    + `${two(date.getHours())}:${two(date.getMinutes())}:${two(date.getSeconds())}`;
}

function showMessage(message) {
  const content = typeof message.content === "string" ? message.content : JSON.stringify(message.content, null, 2);
  return element("article", "",
    element("div", "", element("strong", `${names[message.service]} ${message.service === "orders" ? "for" : "to"} ${message.destination}`), element("small", dateTime(message.receivedAt))),
    element("pre", content), element("small", `Reference: ${message.reference ?? "none"}`));
}

function describe(failure) {
  const what = { error: `answers ${failure.status}`, network: "drops the connection",
    latency: `waits ${failure.seconds} s`, late: `answers ${failure.seconds} s late` }[failure.kind];
  return what + (failure.remaining ? `, ${failure.remaining} left` : ", until turned off");
}

let lastMessages = "";
let lastFailures = "";
async function refresh() {
  const [messages, failures, answers] = await Promise.all([
    call("GET", "messages?service=" + $("filter").value), call("GET", "failures"), call("GET", "answers")]);
  // Redrawing only on changes keeps text selections and keyboard focus.
  if (JSON.stringify(messages) !== lastMessages) {
    lastMessages = JSON.stringify(messages);
    $("messages").replaceChildren(...(messages.length ? messages.map(showMessage) : [element("p", "No messages yet.")]));
  }
  if (JSON.stringify(failures) !== lastFailures) {
    lastFailures = JSON.stringify(failures);
    $("failures").replaceChildren(...Object.entries(failures).map(([service, failure]) => {
      const off = element("button", "Turn off");
      off.onclick = () => run(() => call("DELETE", "failures/" + service));
      return element("li", `${names[service]} ${describe(failure)}`, off);
    }));
  }
  $("answers").replaceChildren(...answers.map(a => element("li", `${a.path}: ${a.status} ${JSON.stringify(a.body)}`)));
}

async function run(action) {
  try {
    await action?.();
    await refresh();
    $("problem").hidden = true;
  } catch (error) {
    $("problem").textContent = error.message;
    $("problem").hidden = false;
  }
}

$("filter").onchange = () => run();
$("clear").onclick = () => run(() => call("DELETE", "messages"));
$("failure").onsubmit = event => {
  event.preventDefault();
  const { service, kind, status, seconds, remaining } = Object.fromEntries(new FormData(event.target));
  run(() => call("PUT", "failures/" + service,
    { kind, status: Number(status), seconds: Number(seconds), remaining: remaining ? Number(remaining) : null }));
};
$("answer").onsubmit = event => {
  event.preventDefault();
  const { path, status, body } = Object.fromEntries(new FormData(event.target));
  run(() => {
    let parsed;
    try { parsed = JSON.parse(body); } catch { throw new Error("Write the body as JSON."); }
    return call("PUT", "answers", { path, status: Number(status), body: parsed });
  });
};
(async function poll() {
  await run();
  setTimeout(poll, 2000);
})();
