// Dashboard client (API_CONTRACT.md section 5). The demo key gates /api/*.
const API_KEY = "demo-key-2026";
const H = { "X-Demo-Key": API_KEY };

async function api(path) {
  const res = await fetch(path, { headers: H });
  if (!res.ok) throw new Error(path + " -> " + res.status);
  return res.json();
}

const $ = (sel) => document.querySelector(sel);
const esc = (s) => (s ?? "").replace(/[&<>"]/g, (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;" }[c]));
const time = (iso) => iso ? new Date(iso).toLocaleTimeString("ar-EG", { hour: "2-digit", minute: "2-digit" }) : "";
const badge = (text, cls) => `<span class="badge ${cls}">${esc(text)}</span>`;

let currentStatus = "";
let selectedId = null;

// ---- health + summary -------------------------------------------------------
async function loadHealth() {
  const el = $("#health"), txt = $("#health-text");
  try {
    const h = await (await fetch("/health")).json();
    el.className = "health " + (h.status === "ok" ? "ok" : "degraded");
    txt.textContent = `${h.status} · DB ${h.db ? "✓" : "✗"} · تقويم ${h.calendar ? "✓" : "✗"} · طابور ${h.queueDepth}`;
  } catch {
    el.className = "health down"; txt.textContent = "غير متصل";
  }
}

async function loadSummary() {
  try {
    const s = await api("/api/summary");
    const cards = [
      [s.conversationsToday, "محادثات اليوم"],
      [s.bookingsToday, "حجوزات اليوم"],
      [s.handoffs, "محوّلة للفريق"],
      [(s.avgFirstResponseMs / 1000).toFixed(1) + "ث", "متوسط زمن الرد"],
    ];
    $("#stats").innerHTML = cards.map(([n, l]) => `<div class="stat"><div class="num">${esc(String(n))}</div><div class="label">${l}</div></div>`).join("");
  } catch (e) { console.error(e); }
}

// ---- conversations ----------------------------------------------------------
async function loadConversations() {
  try {
    const q = currentStatus ? `?status=${currentStatus}` : "";
    const data = await api("/api/conversations" + q);
    $("#convo-items").innerHTML = data.items.map((c) => {
      const last = c.lastMessage ? esc(c.lastMessage.body) : "—";
      return `<li data-id="${c.id}" class="${c.id === selectedId ? "sel" : ""}">
        <div class="name">${esc(c.patient.name || c.patient.maskedPhone || "مريض")}</div>
        <div class="snippet">${last}</div>
        <div class="meta">${badge(c.status, c.status)}<span class="when">${esc(c.displayUpdatedAt || "")}</span></div>
      </li>`;
    }).join("") || `<li class="empty" style="padding:20px;color:#64748b">لا توجد محادثات</li>`;
    document.querySelectorAll("#convo-items li[data-id]").forEach((li) =>
      li.addEventListener("click", () => selectConversation(li.dataset.id)));
  } catch (e) { console.error(e); }
}

async function selectConversation(id) {
  selectedId = id;
  document.querySelectorAll("#convo-items li").forEach((li) => li.classList.toggle("sel", li.dataset.id === id));
  try {
    const c = await api("/api/conversations/" + id);
    const msgs = c.messages.map((m) =>
      `<div class="msg ${m.direction}">${esc(m.body)}<span class="t">${time(m.at)} · ${esc(m.deliveryStatus || "")}${m.sentBy ? " · " + esc(m.sentBy) : ""}</span></div>`).join("");
    const appts = c.appointments.map((a) =>
      `<div>${badge(a.bookingNumber, "state")} ${esc(a.displayStart)} · ${badge(a.calendarSync, a.calendarSync)}</div>`).join("") || "<div class='dt'>لا حجوزات</div>";
    const tl = c.timeline.map((e) => {
      const d = e.type === "state_transition" ? `${esc(e.from)} → ${esc(e.to)}` : (e.detail ? esc(JSON.stringify(e.detail)) : "");
      return `<li><span class="ev">${esc(e.type)}</span> <span class="dt">${d} · ${time(e.at)}</span></li>`;
    }).join("");
    const actions = c.status === "handoff"
      ? `<div class="actions">
           <textarea id="reply-text" placeholder="اكتب ردك للمريض…"></textarea>
           <div class="row">
             <button class="btn primary" onclick="sendReply('${c.id}')">إرسال</button>
             <button class="btn" onclick="resumeBot('${c.id}')">استئناف البوت</button>
           </div>
         </div>`
      : c.status === "bot"
        ? `<div class="actions"><button class="btn warn" onclick="handoff('${c.id}')">تحويل للفريق</button></div>`
        : "";
    $("#convo-detail").innerHTML = `
      <div class="detail-head">
        <div class="who"><div class="name">${esc(c.patient?.name || "مريض")}</div><div class="phone">${esc(c.patient?.maskedPhone || c.patient?.waId || "")}</div></div>
        <div>${badge(c.state, "state")} ${badge(c.status, c.status)}${c.handoffReason ? " " + badge(c.handoffReason, "handoff") : ""}</div>
      </div>
      <div class="section-title">الرسائل</div><div class="msgs">${msgs}</div>
      ${actions}
      <div class="section-title">الحجوزات</div>${appts}
      <div class="section-title">الخط الزمني</div><ul class="timeline">${tl}</ul>`;
  } catch (e) { console.error(e); }
}

// ---- agent actions (handoff / reply / resume) -------------------------------
async function post(path, bodyObj) {
  return fetch(path, {
    method: "POST",
    headers: { ...H, "Content-Type": "application/json" },
    body: bodyObj ? JSON.stringify(bodyObj) : null,
  });
}

async function handoff(id) {
  await post(`/api/conversations/${id}/handoff`, { reason: "patient_request" });
  await selectConversation(id); loadConversations(); loadSummary();
}

async function sendReply(id) {
  const box = document.getElementById("reply-text");
  const text = (box?.value || "").trim();
  if (!text) return;
  const res = await post(`/api/conversations/${id}/reply`, { text });
  if (!res.ok) {
    const e = await res.json().catch(() => ({}));
    alert("فشل الإرسال: " + (e.metaCode || e.code || res.status));
  }
  await selectConversation(id); loadConversations();
}

async function resumeBot(id) {
  await post(`/api/conversations/${id}/resume-bot`);
  await selectConversation(id); loadConversations();
}

// ---- bookings + services ----------------------------------------------------
async function loadBookings() {
  try {
    const data = await api("/api/appointments");
    const rows = data.items.map((a) => `<tr>
      <td class="mono">${esc(a.bookingNumber)}</td>
      <td>${esc(a.service ? a.service.nameAr : "")}</td>
      <td>${esc(a.displayStart)}</td>
      <td>${badge(a.status, "state")}</td>
      <td>${badge(a.calendarSync, a.calendarSync)}</td>
      <td class="mono">${esc(a.patient.maskedPhone || "")}</td>
      <td>${a.reminderSentAt ? "✓" : "—"}</td></tr>`).join("");
    $("#bookings").innerHTML = `<table><thead><tr>
      <th>رقم الحجز</th><th>الخدمة</th><th>الموعد</th><th>الحالة</th><th>التقويم</th><th>الهاتف</th><th>تذكير</th>
      </tr></thead><tbody>${rows || `<tr><td colspan="7" style="color:#64748b">لا حجوزات في المدى</td></tr>`}</tbody></table>`;
  } catch (e) { console.error(e); }
}

async function loadServices() {
  try {
    const data = await api("/api/services");
    $("#services").innerHTML = data.items.map((s) => `<div class="svc">
      <div class="n">${esc(s.nameEn)}</div><div class="ar">${esc(s.nameAr)}</div>
      <div class="price">${esc(String(s.priceAmount))} ${esc(s.currency)}</div>
      <div class="dur">${esc(String(s.durationMinutes))} دقيقة ${s.isActive ? "" : "· غير مفعّلة"}</div></div>`).join("");
  } catch (e) { console.error(e); }
}

// ---- tabs + polling ---------------------------------------------------------
document.querySelectorAll(".tab").forEach((t) => t.addEventListener("click", () => {
  document.querySelectorAll(".tab").forEach((x) => x.classList.remove("active"));
  document.querySelectorAll(".tabpane").forEach((x) => x.classList.remove("active"));
  t.classList.add("active");
  $("#tab-" + t.dataset.tab).classList.add("active");
  if (t.dataset.tab === "bookings") loadBookings();
  if (t.dataset.tab === "services") loadServices();
}));

document.querySelectorAll(".chip").forEach((c) => c.addEventListener("click", () => {
  document.querySelectorAll(".chip").forEach((x) => x.classList.remove("active"));
  c.classList.add("active");
  currentStatus = c.dataset.status;
  loadConversations();
}));

function refresh() { loadHealth(); loadSummary(); loadConversations(); }
refresh();
setInterval(refresh, 15000);
