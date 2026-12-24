'use strict';

(() => {
  const panel = $('#permissions');
  const grant = $('#grant');
  const select = grant.elements.agent;
  const message = $('#permission-status');
  const signed = $('#signed');
  const token = $('#signed textarea');
  const balances = $('#balances');
  const money = value => '$' + (value / 100).toFixed(2);
  const time = value => new Date(value).toLocaleString();
  let version = 0;
  let issuing = false;

  function clear() {
    token.value = '';
    signed.hidden = true;
    $('#grant button').disabled = issuing || !select.value;
  }
  $('#signed button').onclick = () => { clear(); select.focus(); };
  window.addEventListener('pagehide', clear);

  function line(container, text) {
    const p = document.createElement('p');
    p.textContent = text;
    container.append(p);
  }

  function action(container, label, context, run) {
    const button = document.createElement('button');
    button.textContent = label;
    button.setAttribute('aria-label', label + ' · ' + context);
    button.onclick = async () => {
      if (!confirm(label + ' · ' + context + '?')) return;
      button.disabled = true;
      try {
        await run();
        message.textContent = 'Decision recorded.';
        $('#refresh-permissions').focus();
        await refresh();
      } catch (error) {
        button.disabled = false;
        message.textContent = explain(error);
      }
    };
    container.append(button);
  }

  function show(policy) {
    const box = document.createElement('section');
    const heading = document.createElement('h3');
    const context = policy.agent + ' · ' + (policy.sku || policy.category) + ' · ' + money(policy.capCents);
    heading.textContent = context;
    box.append(heading);
    line(box, 'Spent ' + money(policy.spentCents) + ' · Reserved ' + money(policy.reservedCents) +
      ' · Remaining ' + money(policy.capCents - policy.spentCents - policy.reservedCents));
    line(box, policy.thresholdCents ? 'Approval from ' + money(policy.thresholdCents) : 'Approval disabled');
    const active = !policy.revokedAt && Date.parse(policy.expiresAt) > Date.now();
    line(box, policy.revokedAt ? 'Revoked' : (active ? 'Expires ' : 'Expired ') + time(policy.expiresAt));
    if (active) action(box, 'Revoke permission', context, async () => {
      await api('/me/mandates/' + policy.id, 'DELETE');
      clear();
    });
    for (const item of policy.attempts) {
      const detail = policy.agent + ' · ' + item.sku + ' · ' + money(item.amountCents) + ' · ' + item.id.slice(0,8);
      line(box, detail + ' · ' + item.status);
      if (!active || item.status !== 'pending') continue;
      line(box, 'Decide by ' + time(item.deadline));
      for (const approve of [true, false]) {
        action(box, approve ? 'Approve' : 'Deny', detail, () =>
          api('/me/mandates/reviews/' + item.id, 'POST', { approve }));
      }
    }
    balances.append(box);
  }

  async function refresh() {
    if (!panel.open) return;
    const current = ++version;
    try {
      const [agents, policies] = await Promise.all([api('/me/agents'), api('/me/mandates')]);
      if (version !== current || !panel.open) return;
      const previous = select.value;
      select.replaceChildren(new Option('Choose an active agent', ''));
      for (const agent of agents.filter(a => !a.revokedAt)) {
        select.add(new Option(agent.name + ' · ' + agent.id.slice(0,8), agent.id));
      }
      select.value = previous;
      $('#grant button').disabled = issuing || !signed.hidden || !select.value;
      balances.replaceChildren();
      if (select.options.length === 1) line(balances, 'Register an agent under My agents first.');
      for (const policy of policies) show(policy);
    } catch (error) { message.textContent = explain(error); }
  }

  select.onchange = () => { $('#grant button').disabled = issuing || !signed.hidden || !select.value; };
  document.addEventListener('agents-changed', refresh);
  $('#refresh-permissions').onclick = () => { message.textContent = ''; refresh(); };
  panel.ontoggle = () => {
    version++;
    clear();
    message.textContent = '';
    balances.replaceChildren();
    refresh();
  };

  grant.onsubmit = async event => {
    event.preventDefault();
    if (issuing || !signed.hidden || !select.value) return;
    const data = Object.fromEntries(new FormData(grant));
    const policy = { category: data.category, sku: data.sku, capCents: Number(data.cap),
      thresholdCents: Number(data.threshold), minutes: Number(data.minutes) };
    if (policy.thresholdCents > policy.capCents) {
      message.textContent = 'Approval threshold exceeds the maximum.';
      return;
    }
    const subject = select.selectedOptions[0].text;
    if (!confirm('Allow ' + subject + ' to spend up to ' + money(policy.capCents) +
      ' on ' + (policy.sku || policy.category) + ' for ' + policy.minutes + ' minutes? ' +
      (policy.thresholdCents ? 'Approval from ' + money(policy.thresholdCents) : 'No approval required'))) return;
    issuing = true;
    $('#grant button').disabled = true;
    try {
      const result = await api('/me/agents/' + data.agent + '/mandates', 'POST', policy);
      if (!panel.open) return;
      token.value = result.mandate;
      signed.hidden = false;
      token.focus();
      token.select();
      message.textContent = 'Issued to ' + subject + '. This permission is shown once.';
      await refresh();
    } catch (error) {
      message.textContent = 'Refresh approvals and check existing permissions before retrying.';
    } finally {
      issuing = false;
      $('#grant button').disabled = !signed.hidden || !select.value;
    }
  };
})();
