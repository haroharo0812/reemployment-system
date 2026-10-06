// 再雇用制度管理システム 共通スクリプト（CSP によりインラインスクリプトは使わない）
(function () {
  "use strict";
  const $ = (s, r = document) => r.querySelector(s);
  const $$ = (s, r = document) => Array.from(r.querySelectorAll(s));
  const token = () => ($('input[name="__RequestVerificationToken"]') || {}).value || "";

  // ---- サイドバー（狭い画面） ----
  $$("[data-menu-toggle]").forEach(b => b.addEventListener("click", () => $(".sidebar")?.classList.toggle("open")));

  // ---- 行クリックで詳細へ ----
  $$("tr[data-href]").forEach(tr => {
    tr.classList.add("row-link");
    tr.addEventListener("click", e => { if (!e.target.closest("a,button,input,select,label,textarea")) location.href = tr.dataset.href; });
  });

  // ---- 確認ダイアログ ----
  document.addEventListener("submit", e => {
    const btn = e.submitter;
    const msg = btn?.dataset.confirm || e.target.dataset.confirm;
    if (msg && !confirm(msg)) e.preventDefault();
  });

  // ---- 文字数カウンター ----
  function counter(el) {
    const max = parseInt(el.dataset.max || el.getAttribute("maxlength") || "0", 10);
    if (!max) return;
    let c = el.parentElement.querySelector(".counter");
    if (!c) { c = document.createElement("div"); c.className = "counter"; c.setAttribute("aria-live", "polite"); el.insertAdjacentElement("afterend", c); }
    const len = el.value.replace(/\r\n/g, "\n").length;
    c.textContent = `${len} / ${max} 文字`;
    c.classList.toggle("over", len > max);
  }
  $$("textarea[data-max], input[data-max]").forEach(el => { counter(el); el.addEventListener("input", () => counter(el)); });

  // ---- 「その他」を選んだときだけ自由記述欄を出す ----
  function syncOther(root) {
    $$("[data-other-for]", root).forEach(box => {
      const name = box.dataset.otherFor;
      const want = box.dataset.otherValue || "その他";
      const sel = $$(`[name="${CSS.escape(name)}"]`);
      const on = sel.some(x => (x.tagName === "SELECT" ? x.value === want : x.checked && x.value === want));
      box.hidden = !on;
      const input = $("input,textarea", box);
      if (input) { input.disabled = !on; }
    });
  }
  document.addEventListener("change", e => { if (e.target.closest("form")) syncOther(e.target.closest("form")); });
  syncOther(document);

  // ---- 権限マトリクスの色 ----
  $$(".matrix select").forEach(s => {
    const paint = () => { s.parentElement.className = "cell-" + s.value; };
    paint(); s.addEventListener("change", paint);
  });

  // ---- 一覧の一括選択 ----
  $$("[data-check-all]").forEach(all => all.addEventListener("change", () => {
    $$(`input[type=checkbox][name="${all.dataset.checkAll}"]`).forEach(c => { c.checked = all.checked; });
  }));

  // ---- ログイン画面のデモアカウント ----
  $$("[data-demo-login]").forEach(b => b.addEventListener("click", () => {
    $("#LoginId").value = b.dataset.demoLogin;
    $("#Password").value = b.dataset.demoPass;
    $("#Password").focus();
  }));

  // ---- 印刷 ----
  $$("[data-print]").forEach(b => b.addEventListener("click", () => window.print()));

  // ============ 応募フォーム（ステップ形式・自動保存） ============
  const wizard = $("[data-wizard]");
  if (wizard) {
    const form = wizard.closest("form") || wizard;
    const steps = $$(".step", wizard);
    const navItems = $$(".wizard-nav li");
    const bar = $(".progress span");
    const saveState = $(".save-state");
    let current = Math.max(0, steps.findIndex(s => s.classList.contains("on")));

    function validateField(el) {
      const box = el.closest(".field");
      if (!box) return true;
      let msg = "";
      const label = box.dataset.label || "この項目";
      const other = $(".other-input:not([hidden]) input, .other-input:not([hidden]) textarea", box);
      if (other && !other.disabled && !other.value.trim() && box.dataset.kind !== "consent" && !el.closest(".other-input")) {
        msg = `「${label}」で「その他」を選んだ場合は内容を入力してください。`;
      } else if (el.type === "checkbox" && box.dataset.required === "true" && box.dataset.kind === "consent") {
        if (!el.checked) msg = `「${label}」への同意が必要です。`;
      } else if (el.type === "radio" || el.type === "checkbox") {
        const group = $$(`[name="${CSS.escape(el.name)}"]`, box);
        if (box.dataset.required === "true" && !group.some(g => g.checked)) msg = `「${label}」を選択してください。`;
      } else if (!el.disabled) {
        const v = el.value.trim();
        const len = v.replace(/\r\n/g, "\n").length;
        if (el.required && !v) msg = el.tagName === "SELECT" ? `「${label}」を選択してください。` : `「${label}」を入力してください。`;
        else if (v && el.dataset.min && len < +el.dataset.min) msg = `「${label}」は ${el.dataset.min} 文字以上で入力してください（現在 ${len} 文字）。`;
        else if (v && el.dataset.max && len > +el.dataset.max) msg = `「${label}」は ${el.dataset.max} 文字以内で入力してください（現在 ${len} 文字）。`;
        else if (v && el.type === "email" && !/^[^@\s]+@[^@\s]+\.[^@\s]+$/.test(v)) msg = `「${label}」はメールアドレスの形式で入力してください。`;
        else if (v && el.type === "tel" && !/^[0-9０-９+\-‐ー（）() ]{10,20}$/.test(v)) msg = `「${label}」は電話番号（数字とハイフン）で入力してください。`;
      }
      let err = $(".error.client", box);
      if (msg) {
        if (!err) { err = document.createElement("div"); err.className = "error client"; err.id = (el.id || el.name) + "-err"; box.appendChild(err); }
        err.textContent = msg;
        $$("input,select,textarea", box).forEach(x => { x.setAttribute("aria-invalid", "true"); x.setAttribute("aria-describedby", err.id); });
        return false;
      }
      if (err) err.remove();
      $$("input,select,textarea", box).forEach(x => x.removeAttribute("aria-invalid"));
      return true;
    }

    function validateStep(i) {
      let ok = true, first = null;
      const seen = new Set();
      $$(".field input:not([type=hidden]), .field select, .field textarea", steps[i]).forEach(el => {
        if (el.closest(".other-input")) return;   // 「その他」の記述欄は親の項目と一緒に検証する
        const key = el.type === "radio" || (el.type === "checkbox" && el.closest(".field").dataset.kind !== "consent") ? el.name : el.name + "#" + (el.id || "");
        if (seen.has(key)) return; seen.add(key);
        if (!validateField(el)) { ok = false; first = first || el; }
      });
      navItems[i]?.classList.toggle("err", !ok);
      if (first) first.focus();
      return ok;
    }

    function show(i) {
      steps.forEach((s, k) => s.classList.toggle("on", k === i));
      navItems.forEach((n, k) => { n.classList.toggle("on", k === i); n.querySelector("button")?.setAttribute("aria-current", k === i ? "step" : "false"); });
      if (bar) bar.style.width = `${Math.round(((i + 1) / steps.length) * 100)}%`;
      current = i;
      if (steps[i].dataset.review !== undefined) buildReview();
      const h = $("h2", steps[i]); if (h) { h.setAttribute("tabindex", "-1"); h.focus({ preventScroll: false }); }
      window.scrollTo({ top: 0, behavior: "smooth" });
      const hidden = $("#CurrentStep"); if (hidden) hidden.value = i;
    }

    $$("[data-next]", wizard).forEach(b => b.addEventListener("click", () => {
      if (!validateStep(current)) return;
      navItems[current]?.classList.add("done");
      save();
      show(Math.min(current + 1, steps.length - 1));
    }));
    $$("[data-prev]", wizard).forEach(b => b.addEventListener("click", () => show(Math.max(0, current - 1))));
    navItems.forEach((n, i) => n.querySelector("button")?.addEventListener("click", () => show(i)));
    $$(".field input:not([type=hidden]), .field select, .field textarea", wizard).forEach(el => {
      if (el.closest(".other-input")) return;
      el.addEventListener("blur", () => { if (el.value) validateField(el); });
    });

    // 提出前に全ステップを検証
    form.addEventListener("submit", e => {
      if (e.submitter?.name !== "handler" && e.submitter?.formAction?.indexOf("handler=Submit") < 0) return;
      for (let i = 0; i < steps.length; i++) {
        if (steps[i].dataset.review !== undefined) continue;
        if (!validateStep(i)) { e.preventDefault(); show(i); validateStep(i); return; }
      }
    });

    // 自動保存（入力が止まって 1.5 秒後）
    let timer = null, dirty = false;
    function setState(cls, text) { if (!saveState) return; saveState.className = "save-state " + cls; $(".txt", saveState).textContent = text; }
    async function save() {
      if (!dirty) return;
      dirty = false;
      setState("saving", "保存しています…");
      try {
        const fd = new FormData(form);
        const res = await fetch(form.dataset.autosave, { method: "POST", body: fd, headers: { "X-CSRF-TOKEN": token() } });
        if (!res.ok) throw new Error(res.status);
        const j = await res.json();
        setState("", "下書きを自動保存しました（" + j.savedAt + "）");
      } catch { dirty = true; setState("error", "自動保存できませんでした。通信状態をご確認ください。"); }
    }
    form.addEventListener("input", () => { dirty = true; clearTimeout(timer); timer = setTimeout(save, 1500); });
    form.addEventListener("change", () => { dirty = true; clearTimeout(timer); timer = setTimeout(save, 800); });
    window.addEventListener("beforeunload", e => { if (dirty) { save(); } });

    // 確認ステップの内容を組み立てる
    function buildReview() {
      const out = $("[data-review-out]", wizard);
      if (!out) return;
      out.innerHTML = "";
      steps.forEach(s => {
        if (s.dataset.review !== undefined || !$(".field[data-label]", s)) return;
        const sec = document.createElement("section");
        sec.className = "card flat";
        const h = document.createElement("h3"); h.textContent = $("h2", s)?.textContent || ""; sec.appendChild(h);
        const dl = document.createElement("dl"); dl.className = "kv";
        $$(".field", s).forEach(f => {
          const label = f.dataset.label; if (!label) return;
          let v = "";
          const sel = $("select", f), ta = $("textarea:not([disabled])", f), inp = $$("input", f);
          if (sel) { v = sel.options[sel.selectedIndex]?.text || ""; if (sel.value === "") v = ""; }
          if (inp.some(i => i.type === "radio" || i.type === "checkbox")) {
            v = inp.filter(i => (i.type === "radio" || i.type === "checkbox") && i.checked).map(i => f.dataset.kind === "consent" ? "同意する" : (i.closest("label")?.querySelector(".pc-body b")?.textContent || i.closest("label")?.textContent.trim() || i.value)).join("、");
          } else if (!sel && !ta) v = inp.find(i => i.type !== "hidden")?.value || "";
          if (ta) v = ta.value;
          const other = $("[data-other-for] input:not([disabled])", f);
          if (other && other.value) v += "（" + other.value + "）";
          const dt = document.createElement("dt"); dt.textContent = label;
          const dd = document.createElement("dd"); dd.textContent = v || "—";
          dl.append(dt, dd);
        });
        sec.appendChild(dl);
        out.appendChild(sec);
      });
    }
    show(current);
  }

  // ============ チャット（10 秒ごとに新着を取得） ============
  const pane = $("[data-chat]");
  if (pane) {
    const box = $(".chat-msgs", pane);
    const me = pane.dataset.me;
    const url = pane.dataset.poll;
    box.scrollTop = box.scrollHeight;
    function esc(s) { const d = document.createElement("div"); d.textContent = s; return d.innerHTML; }
    async function poll() {
      const last = $$(".msg", box).map(m => +m.dataset.id).reduce((a, b) => Math.max(a, b), 0);
      try {
        const res = await fetch(`${url}&after=${last}`, { headers: { "Accept": "application/json" } });
        if (!res.ok) return;
        const list = await res.json();
        const atBottom = box.scrollHeight - box.scrollTop - box.clientHeight < 80;
        list.forEach(m => {
          if ($(`.msg[data-id="${m.id}"]`, box)) return;
          const div = document.createElement("div");
          div.className = "msg" + (String(m.senderId) === me ? " mine" : "");
          div.dataset.id = m.id;
          div.innerHTML = `<div><div class="m-meta">${esc(m.sender)}・${esc(m.sentAt)}</div><div class="bubble">${esc(m.body)}${m.attachment ? `<br><a class="attach" href="${esc(m.attachmentUrl)}">📎 ${esc(m.attachment)}</a>` : ""}</div></div>`;
          box.appendChild(div);
        });
        $(".empty", box)?.remove();
        if (list.length && atBottom) box.scrollTop = box.scrollHeight;
      } catch { /* 通信できないときは次回に再試行 */ }
    }
    setInterval(poll, 10000);
    const ta = $("textarea", pane);
    ta?.addEventListener("keydown", e => { if (e.key === "Enter" && (e.ctrlKey || e.metaKey)) { e.preventDefault(); ta.form.requestSubmit(); } });
  }
})();
