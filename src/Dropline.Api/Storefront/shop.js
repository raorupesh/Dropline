'use strict';
const $ = selector => document.querySelector(selector);
const dialog = $('#access');
const form = $('#access form');
$('#guide').onclick = () => $('#instructions').showModal();
const notice = $('#notice');
const account = $('#account');
let shopper;

async function api(path, method = 'GET', body, key) {
  const headers = {};
  if (method !== 'GET') headers['X-CSRF-TOKEN'] = (await api('/auth/csrf')).token;
  if (key) headers['Idempotency-Key'] = key;
  if (body) headers['Content-Type'] = 'application/json';
  const response = await fetch('/api/v1' + path, {
    method, headers, body: JSON.stringify(body), signal: AbortSignal.timeout(10000)
  });
  if (!response.ok) {
    const message = {
      400: 'Check your details and try again.',
      401: 'Sign in again to continue.',
      403: 'Admission expired. Refresh to rejoin.',
      409: 'This action is no longer available. Refresh for the latest status.',
      429: 'Too many attempts. Wait a minute and retry.',
      503: 'Service temporarily unavailable. Retry shortly.'
    }[response.status] || 'Request failed. Refresh for the latest status.';
    throw Object.assign(new Error(message), { status: response.status });
  }
  const text = await response.text();
  return text ? JSON.parse(text) : null;
}

function explain(error) {
  return error.status ? error.message : 'Connection interrupted. Retry the same action.';
}

$('#close').onclick = () => dialog.close();
dialog.onclose = () => { form.reset(); $('#problem').textContent = ''; };
account.onclick = async () => {
  if (!shopper) return dialog.showModal();
  try {
    await api('/auth/logout', 'POST', {});
    location.reload();
  } catch (error) {
    notice.textContent = explain(error);
  }
};

form.onsubmit = async event => {
  event.preventDefault();
  const credentials = Object.fromEntries(new FormData(form));
  const register = event.submitter?.value === 'register';
  const buttons = form.querySelectorAll('button');
  buttons.forEach(button => button.disabled = true);
  try {
    if (register) await api('/auth/register', 'POST', { ...credentials, displayName: 'Shopper' });
    await api('/auth/login', 'POST', credentials);
    location.reload();
  } catch (error) {
    $('#problem').textContent = error.status === 401 ? 'Check your email and password.' : explain(error);
  } finally {
    buttons.forEach(button => button.disabled = false);
  }
};

function release(drop, hold) {
  const article = $('#card').content.firstElementChild.cloneNode(true);
  $('#drops').append(article);
  const find = selector => article.querySelector(selector);
  const path = '/drops/' + drop.id;
  const actions = find('.actions');
  const status = find('.status');
  const position = find('.position');
  const title = find('h2');
  title.id = 'release-' + drop.id;
  article.setAttribute('aria-labelledby', title.id);
  const clock = find('.clock');
  const money = new Intl.NumberFormat(undefined, { style: 'currency', currency: drop.currency });
  find('h2').textContent = drop.name;
  find('small').textContent = drop.sku;
  if (drop.sku === 'TIDE-02') {
    article.classList.add('tide');
    find('img').src = '/low.svg';
  }
  find('.desc').textContent = drop.description;
  find('.row strong').textContent = money.format(drop.priceCents / 100);
  let deadline, stream, timer, busy = false, held = false;

  function show(message, ...options) {
    const restore = actions.contains(document.activeElement) || document.activeElement === status;
    position.textContent = '';
    status.textContent = message;
    actions.replaceChildren();
    for (const [label, run] of options) {
      const button = document.createElement('button');
      button.textContent = label;
      button.setAttribute('aria-label', label + ' · ' + drop.name);
      if (actions.children.length) button.className = 'secondary';
      button.onclick = async () => {
        if (busy) return;
        busy = true;
        actions.setAttribute('aria-busy', 'true');
        try { await run(); }
        catch (error) { status.textContent = explain(error); }
        finally { busy = false; actions.removeAttribute('aria-busy'); }
      };
      actions.append(button);
    }
    if (restore) (actions.firstElementChild || status).focus();
  }

  function tick() {
    const now = Date.now();
    const upcoming = Date.parse(drop.opensAt) > now;
    const end = Date.parse(deadline || (upcoming ? drop.opensAt : drop.closesAt));
    const left = Math.max(0, Math.ceil((end - now) / 1000));
    const badge = deadline ? (left ? (held ? 'Reserved' : 'Your turn') : 'Expired') :
      !left ? 'Closed' : upcoming ? 'Upcoming' : 'Live';
    if (find('b').textContent !== badge) find('b').textContent = badge;
    article.classList.toggle('live',badge === 'Live');
    clock.textContent = (deadline ? 'Time remaining' : upcoming ? 'Opens in' : 'Closes in') +
      ' · ' + Math.floor(left / 60) + 'm ' + String(left % 60).padStart(2,'0') + 's';
    if (!left) {
      clearInterval(timer);
      stream?.close();
      show(deadline ? 'Time expired. Check your latest status.' : 'This release has closed.', refresh);
    }
    return left > 0;
  }
  const refresh = ['Refresh', () => location.reload()];
  function finish(message, badge = message) {
    clearInterval(timer);
    stream?.close();
    clock.textContent = '';
    find('b').textContent = badge;
    article.classList.remove('live');
    show(message);
  }

  function queue(place) {
    if (place.state === 'admitted') {
      stream?.close();
      stream = null;
      deadline = place.expiresAt;
      if (!tick()) return;
      const key = crypto.randomUUID();
      let token;
      show('Your turn. Reserve before admission expires.', ['Reserve one pair', async () => {
        token ??= (await api(path + '/admission', 'POST', {})).admissionToken;
        reserved(await api(path + '/reservations', 'POST', { admissionToken: token }, key));
      }]);
    } else if (place.state === 'waiting') {
      if (!stream) show('Waiting for admission.');
      const rank = 'Queue position ' + place.position;
      if (position.textContent !== rank) position.textContent = rank;
      if (!stream) {
        stream = new EventSource('/api/v1' + path + '/queue/stream');
        const update = event => queue(JSON.parse(event.data));
        stream.addEventListener('queue-update', update);
        stream.addEventListener('admission', update);
        stream.onerror = () => {
          stream.close();
          stream = null;
          show('Live connection paused.', ['Reconnect', async () => queue(await api(path + '/queue'))]);
        };
      }
    } else {
      stream?.close();
      stream = null;
      show('Your place was lost. Join again for a new position.', join);
    }
  }

  async function track(id) {
    try {
      const order = await api('/me/orders/' + id);
      if (order.fulfilled) return finish('Demo order fulfilled. No payment was taken.', 'Fulfilled');
      if (order.status === 'declined') {
        finish('Payment declined. Your pair was released.', 'Released');
        return show(status.textContent, refresh);
      }
      const message = order.status === 'paid' ? 'Payment simulated. Preparing order…' : 'Processing demo order…';
      if (status.textContent !== message) show(message);
      setTimeout(() => track(id), 2000);
    } catch (error) { show(explain(error), ['Check order', () => track(id)]); }
  }

  function reserved(item) {
    held = true;
    deadline = item.expiresAt;
    if (!tick()) return;
    clearInterval(timer);
    timer = setInterval(tick, 1000);
    const key = crypto.randomUUID();
    const checkout = ['Simulate checkout', async () => {
      clearInterval(timer);
      clock.textContent = '';
      find('b').textContent = 'Processing';
      show('Confirming your order…');
      try {
        const order = await api('/checkout', 'POST',
          { reservationId: item.id, paymentMethod: 'demo_success' }, key);
        await track(order.id);
      } catch (error) {
        if (!tick()) return;
        timer = setInterval(tick, 1000);
        show(explain(error), checkout, refresh);
      }
    }];
    show('Reserved until ' + new Date(deadline).toLocaleTimeString() + ' · ' +
      money.format(item.priceCents / 100), checkout, ['Cancel hold', async () => {
        await api('/me/reservations/' + item.id, 'DELETE');
        deadline = null;
        held = false;
        show('Hold cancelled. Your pair was released.', join);
        tick();
      }]);
  }

  const join = ['Join queue', async () => queue(await api(path + '/queue/join', 'POST', {}))];
  timer = setInterval(tick, 1000);
  tick();
  if (hold?.state === 'held') return reserved(hold);
  if (hold?.state === 'paid') return finish('Paid · Demo purchase recorded', 'Paid');
  if (hold?.state === 'paying') {
    finish('Pending approval or payment. Check Spending permissions and approvals for agent requests.', 'Pending');
    return show(status.textContent, refresh);
  }
  if (drop.state === 'closed' || drop.soldOut) return finish(drop.soldOut ? 'Sold out' : 'Closed');
  if (Date.parse(drop.opensAt) > Date.now() + 300000) return show('Queue opens five minutes before release.', refresh);
  show(drop.available + (drop.available === 1 ? ' pair available' : ' pairs available'),
    shopper ? join : ['Sign in to join', () => dialog.showModal()]);
}

async function start() {
  const drops = await api('/drops');
  try { shopper = await api('/me'); }
  catch (error) { if (error.status !== 401) throw error; }
  if (shopper) {
    account.textContent = 'Sign out';
    account.removeAttribute('aria-haspopup');
    setupAgents();
    $('#permissions').hidden = false;
  }
  const holds = shopper ? await api('/me/reservations') : [];
  notice.textContent = '';
  for (const drop of drops) {
    release(drop, holds.find(item => item.dropId === drop.id && item.state !== 'released'));
  }
  if (!drops.length) notice.textContent = 'No releases scheduled.';
}
start().catch(error => notice.textContent = explain(error));

function setupAgents() {
  const panel = $('#agents');
  const list = $('#agent-list');
  const create = $('#new-agent');
  const message = $('#agent-status');
  const issued = $('#issued');
  const field = $('#issued input');
  const submit = $('#new-agent button');
  let generation = 0;
  let creating = false;
  panel.hidden = false;

  function forget() {
    field.value = '';
    issued.hidden = true;
    submit.disabled = creating;
    message.textContent = '';
  }
  $('#issued button').onclick = () => { forget(); create.elements.name.focus(); };
  window.addEventListener('pagehide', forget);
  panel.ontoggle = () => {
    generation++;
    forget();
    list.replaceChildren();
    if (panel.open) refresh();
  };

  async function refresh() {
    const current = ++generation;
    try {
      const agents = await api('/me/agents');
      if (!panel.open || current !== generation) return;
      list.replaceChildren();
      for (const agent of agents) {
        const row = document.createElement('li');
        const label = document.createElement('span');
        const used = agent.lastUsedAt ? new Date(agent.lastUsedAt).toLocaleString() : 'Never';
        label.textContent = agent.name + (agent.revokedAt ? ' · Revoked' : ' · Last used ' + used);
        row.append(label);
        if (!agent.revokedAt) {
          const revoke = document.createElement('button');
          revoke.type = 'button';
          revoke.className = 'secondary';
          revoke.textContent = 'Revoke';
          revoke.setAttribute('aria-label', 'Revoke ' + agent.name);
          revoke.onclick = async () => {
            if (!confirm('Revoke access for ' + agent.name + '? This cannot be undone.')) return;
            revoke.disabled = true;
            try {
              await api('/me/agents/' + agent.id, 'DELETE');
              forget();
              message.textContent = 'Agent revoked.';
              create.elements.name.focus();
              await refresh();
            } catch (error) {
              revoke.disabled = false;
              message.textContent = explain(error);
            }
          };
          row.append(revoke);
        }
        list.append(row);
      }
      if (!agents.length) message.textContent = 'No agents registered.';
      document.dispatchEvent(new Event('agents-changed'));
    } catch (error) { message.textContent = explain(error); }
  }

  create.onsubmit = async event => {
    event.preventDefault();
    if (creating || !issued.hidden) return;
    creating = true;
    submit.disabled = true;
    const current = generation;
    try {
      const result = await api('/me/agents', 'POST', { name: create.elements.name.value.trim() });
      create.reset();
      if (current === generation && panel.open) {
        field.value = result.key;
        issued.hidden = false;
        message.textContent = 'Registered. This key is shown once.';
        field.focus();
        field.select();
      }
      if (panel.open) await refresh();
    } catch (error) {
      message.textContent = error.status === 409 ? 'Five agents are active. Revoke one to register another.'
        : error.status ? explain(error) : 'Check the agent list before retrying. Revoke any entry whose key was lost.';
    } finally {
      creating = false;
      submit.disabled = !issued.hidden;
    }
  };
}
