const $ = id => document.getElementById(id);
let token = sessionStorage.getItem("northpole-token") || "";
let snapshot = null, selected = null, busy = false, polling = false;
if ($("token")) $("token").value = token;

async function api(path, body) {
  const response = await fetch("/api/" + path, {
    method: body === undefined ? "GET" : "POST",
    headers: { "X-Presenter-Token": token, "Content-Type": "application/json" },
    body: body === undefined ? undefined : JSON.stringify(body)
  });
  const result = await response.json();
  if (!response.ok) throw new Error(result.detail || `HTTP ${response.status}`);
  return result;
}

function showError(error) {
  $("error").hidden = false;
  $("error").textContent = error.message;
}

function textElement(tag, text, className) {
  const element = document.createElement(tag);
  element.textContent = text;
  if (className) element.className = className;
  return element;
}

function render() {
  const { orders, queue, control, worker, agents } = snapshot;
  if ($("backlog")) $("backlog").textContent = queue.active;
  if ($("deadletters")) $("deadletters").textContent = queue.deadLetter;
  if ($("delivered")) $("delivered").textContent = orders.filter(o => o.status === "Delivered").length;
  if ($("workers")) $("workers").textContent = control.concurrency;
  if ($("replica")) $("replica").textContent = `${worker.workerId} / ${control.paused ? "PAUSED" : "RECEIVING"}`;
  $("connection").textContent = worker.ready ? "Connected to Azure" : "Agents initializing";
  if ($("agents")) {
    $("agents").replaceChildren();
    agents.forEach((agent, index) => {
      const card = textElement("article", "", "agent");
      card.append(textElement("div", index === 4 ? "\u{1F385}" : "\u{1F384}", "icon"),
        textElement("strong", ["Pip", "Wren", "Tinsel", "Dash", "Santa"][index]),
        textElement("small", `${agent.name} / v${agent.version}`));
      $("agents").append(card);
    });
  }
  if ($("orders")) {
    $("orders").replaceChildren();
    for (const order of orders) {
      const row = document.createElement("tr");
      row.append(textElement("td", order.id.slice(0, 8)), textElement("td", order.status, "status " + order.status.toLowerCase()));
      for (let stage = 0; stage < 5; stage++) {
        const cell = document.createElement("td");
        cell.append(textElement("span", stage < order.nextStage ? "\u2713" : String(stage + 1),
          "stage" + (stage < order.nextStage ? " complete" : order.status === "Running" && stage === order.nextStage ? " running" : "")));
        row.append(cell);
      }
      row.append(textElement("td", order.deliveredHouseId || order.letter.houseId));
      const cell = document.createElement("td"), button = textElement("button", "Inspect");
      button.addEventListener("click", () => { selected = order.id; renderTrace(); });
      cell.append(button); row.append(cell); $("orders").append(row);
    }
  }
  renderTrace();
}

function renderTrace() {
  if (!$("trace") || !snapshot) return;
  const order = snapshot.orders.find(o => o.id === selected);
  if (!order) return;
  $("selection").textContent = `Order ${order.id} / ${order.status} / generation ${order.generation} / ${order.gifts.length} gifts / ${order.gifts.reduce((n, gift) => n + gift.weightKg, 0)} kg`;
  $("trace").textContent = order.events.map(e => `${e.time}  ${e.stage}  [${e.kind}]  ${e.worker}\n${e.detail}`).join("\n\n");
  $("duplicate").disabled = order.nextStage === 0 || busy;
}

async function refresh() {
  if (!token || polling) return;
  polling = true;
  try { snapshot = await api("status"); render(); }
  catch (error) { showError(error); }
  finally { polling = false; }
}

$("unlock").addEventListener("click", async () => {
  token = $("token").value;
  sessionStorage.setItem("northpole-token", token);
  $("error").hidden = true;
  await refresh();
});

async function act(action) {
  if (busy) return;
  busy = true; $("error").hidden = true;
  document.querySelectorAll("[data-action]").forEach(button => button.disabled = true);
  try {
    const control = snapshot?.control || { concurrency: 2, paused: false };
    let result;
    if (action === "batch") result = await api("batches", { count: 10 });
    if (action === "one") result = await api("batches", { count: 1 });
    if (action === "poison") result = await api("batches", { count: 1, poisonWarehouse: true });
    if (action === "transient") result = await api("batches", { count: 1, transientWarehouse: true });
    if (action === "recover") result = await api("recover", {});
    if (action === "safety") result = await api("guardrail-probe", {});
    if (action === "scale") result = await api("control", { concurrency: 10, paused: control.paused });
    if (action === "slow") result = await api("control", { concurrency: 1, paused: control.paused });
    if (action === "pause") result = await api("control", { concurrency: control.concurrency, paused: true });
    if (action === "resume") result = await api("control", { concurrency: control.concurrency, paused: false });
    if (result.orderIds) selected = result.orderIds[0];
    if (result.orderId) selected = result.orderId;
    if (action === "safety") {
      $("result").textContent = [
        `Prompt Shields: ${result.verdict.promptAttack ? "prompt attack detected" : "no prompt attack detected"}.`,
        result.verdict.allowed ? "Decision: classifier allowed the probe. This is not a successful block." : "Decision: blocked before agent processing.",
        `Order: ${result.orderId}`,
        "The test probe is never queued, regardless of the classifier verdict."
      ].join("\n");
    } else {
      $("result").textContent = JSON.stringify(result, null, 2);
    }
    await refresh();
  } catch (error) { showError(error); }
  finally { busy = false; document.querySelectorAll("[data-action]").forEach(button => button.disabled = false); }
}

document.querySelectorAll("[data-action]").forEach(button => button.addEventListener("click", () => act(button.dataset.action)));
if ($("duplicate")) $("duplicate").addEventListener("click", async () => {
  try { $("result").textContent = JSON.stringify(await api(`orders/${selected}/duplicate`, {})); }
  catch (error) { showError(error); }
});
setInterval(refresh, 4000);
refresh();
