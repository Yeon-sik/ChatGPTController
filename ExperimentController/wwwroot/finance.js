import {api, refresh, esc, toast} from './shared.js';

const usdFormat = new Intl.NumberFormat('en-US', { style: 'currency', currency: 'USD' });
const amountFormat = new Intl.NumberFormat('en-US', {maximumFractionDigits: 18});
const money = n => n == null ? 'UNKNOWN' : usdFormat.format(n);
const eth = n => n == null ? 'UNKNOWN' : `${amountFormat.format(n)} ETH`;
const time = t => t ? new Date(t).toLocaleString('ko-KR') : 'UNKNOWN';
const kinds = {
    INCOME: '지갑 외 수익', EXPENSE: '지갑 외 지출',
    SUBSCRIPTION: '구독료', INFRA: '인프라 비용', OTHER: '기타 운영비',
    CAPITAL_IN: '추가 원금 입금', CAPITAL_OUT: '원금 인출'
};

export function renderChart(root, summary) {
    const days = summary.daily;
    if (!days.length) {
        root.innerHTML = `<div class="stack">
            <p>아직 일별 평가 기록이 없습니다.</p>
            <p class="muted">자산에서 ETH 잔액과 USD 시세를 ${summary.testMode ? '수동 입력' : '조회하거나 입력'}하면 첫 평가액이 표시됩니다.</p>
        </div>`;
        return;
    }

    const width = Math.max(260, Math.floor(root.getBoundingClientRect().width));
    const values = days.map(d => d.assetsUsd);
    const low = Math.min(...values), high = Math.max(...values);
    const first = Date.parse(days[0].day), last = Date.parse(days.at(-1).day);
    const dayMs = 86400000;
    const y = v => high === low ? 76 : 16 + (high-v) / (high-low) * 116;
    const plotLeft = Math.min(width * .42, Math.max(money(high).length, money(low).length) * 8 + 12);
    const x = d => first === last ? (width+plotLeft)/2 :
        plotLeft + (Date.parse(d.day)-first) / (last-first) * (width-plotLeft-10);
    const ticks = high-low < 0.01 ? [high] : high-low < 0.02 ? [high,low] : [high, (high+low)/2, low];
    const axis = ticks.map(v => `
        <text x="0" y="${y(v)+4}">${money(v)}</text>
        <line x1="${plotLeft}" x2="${width}" y1="${y(v)}" y2="${y(v)}" stroke="var(--line)" />
    `).join('');
    // Leave gaps on days where no valuation exists.
    const points = days.map((d,i) => {
        const command = i && Date.parse(d.day)-Date.parse(days[i-1].day) === dayMs ? 'L' : 'M';
        return `${command} ${x(d)} ${y(d.assetsUsd)}`;
    }).join(' ');
    const dots = days.map(d => `<circle cx="${x(d)}" cy="${y(d.assetsUsd)}" r="3.5" fill="var(--accent)">
        <title>${esc(d.day)} · ${money(d.assetsUsd)} · ${esc(d.source)}</title></circle>`).join('');
    const dates = days.length === 1
        ? `<text x="${x(days[0])}" y="160" text-anchor="middle">${esc(days[0].day)}</text>`
        : `<text x="${plotLeft}" y="160">${esc(days[0].day.slice(width < 370 ? 5 : 0))}</text>
           <text x="${width}" y="160" text-anchor="end">${esc(days.at(-1).day.slice(width < 370 ? 5 : 0))}</text>`;
    root.innerHTML = `<svg width="100%" viewBox="0 0 ${width} 172" role="img" fill="var(--muted)" font-size="12"
        aria-label="UTC 기준 일별 평가 자산. 마지막 기록 ${esc(days.at(-1).day)} ${money(values.at(-1))}">
        ${axis}${dates}<path fill="none" d="${points}" stroke="var(--accent)" stroke-width="2" />${dots}
    </svg>`;
}

const figure = (label, value) => `<div class="metric"><span class="label">${label}</span><div class="value">${value}</div></div>`;
const basis = '<label>보유 ETH 총 취득 원가 (USD)<input type="number" min="0" step="any" name="basisUsd" placeholder="선택"></label>';
function table(headings, rows, empty) {
    if (rows.length === 0) return `<p class="muted">${empty}</p>`;
    return `<div class="table-wrap"><table><thead><tr>${headings.map(h => `<th>${h}</th>`).join('')}</tr></thead>
        <tbody>${rows.map(cells => `<tr>${cells.map(c => `<td>${c}</td>`).join('')}</tr>`).join('')}</tbody></table></div>`;
}

export function renderFinance(root, summary) {
    const f = summary;
    const sync = f.ready ? `<form class="row" data-finance="sync">${basis}<button class="primary">지갑 조회</button></form>`
        : `<p class="muted">${f.testMode ? '테스트 모드에서는 수동 입력만 사용할 수 있습니다.' :
            '실험 노트북에서 공개 주소와 HTTPS RPC 설정을 확인하세요.'}</p>`;
    const sources = f.testMode ? ['TEST'] : ['MetaMask', 'Coinbase', 'Etherscan'];
    const sourceSelect = sources.map(s => `<option>${s}</option>`).join('');
    const ledgerRows = f.entries.map(e => [
        time(e.at), esc(kinds[e.kind]), money(e.usd),
        e.voidedAt ? `취소됨 · ${time(e.voidedAt)}` : `<button data-void="${esc(e.id)}">기록 취소</button>`
    ]);
    const transfers = f.transactions.map(t => [
        time(t.at), ({IN:'입금', OUT:'출금', SELF:'자체 이체'})[t.direction], t.failed ? '실패' : '성공',
        eth(t.amountEth), eth(t.gasEth), `<details><summary>${esc(t.hash.slice(0,12))}…</summary><code>${esc(t.hash)}</code></details>`
    ]);
    const dailyRows = f.daily.slice().reverse().map(d =>
        [esc(d.day), money(d.assetsUsd), eth(d.balanceEth), money(d.priceUsd), esc(d.source), time(d.asOf)]);
    root.innerHTML = `<div class="stack">
        <section class="panel stack">
            <div class="panel-head"><h2>평가 자산</h2><span class="muted">초기 자본 ${money(f.initialUsd)}</span></div>
            <div class="grid three">
                ${figure('ETH + 지갑 외 순수익', money(f.assetsUsd))}
                ${figure('순손익', money(f.netUsd))}
                ${figure('초기 자본 대비 ROI', f.roiPercent == null ? 'UNKNOWN' : f.roiPercent.toFixed(2)+'%')}
                ${figure('실현 손익', money(f.realizedUsd))}
                ${figure('미실현 손익', money(f.unrealizedUsd))}
                ${figure('추가 원금 순유입', money(f.capitalFlowUsd))}
            </div>
            <p class="muted">순손익은 초기 자본과 추가 원금 순유입을 뺀 값입니다. 입출금을 분류하고 보유 ETH 총 취득 원가를 입력하면 실현·미실현 손익을 구분합니다.</p>
            <h3>일별 평가액 · UTC</h3>
            <div data-chart></div>
            ${dailyRows.length ? `<details><summary>일별 평가 근거 ${dailyRows.length}건</summary>
                ${table(['일자','평가액','잔액','ETH 단가','출처','조회·입력 시각'], dailyRows)}</details>` : ''}
        </section>
        <section class="panel stack">
            <div class="panel-head"><h2>Ethereum 메인넷</h2><span class="muted">ETH만 조회 · 서명 없음</span></div>
            ${f.address ? `<code>${esc(f.address.slice(0,10))}…${esc(f.address.slice(-7))}</code>` : ''}
            ${f.warning ? `<p role="alert">${esc(f.warning)}</p>` : ''}
            <p>${eth(f.balanceEth)} · ETH당 ${money(f.priceUsd)} · 취득 원가 ${money(f.basisUsd)}</p>
            <div class="muted">${esc(f.source ?? '출처 없음')} · ${time(f.asOf)}</div>
            ${sync}
            <details ${f.ready ? '' : 'open'}><summary>수동 평가 기록</summary>
                <form class="stack" data-finance="quote">
                    <div class="grid two">
                        <label>ETH 잔액<input name="balanceEth" type="number" step="any" min="0" required></label>
                        <label>ETH 단가 (USD)<input name="priceUsd" type="number" step="any" min="0" required></label>
                        ${basis}<label>가격 출처<select name="source">${sourceSelect}</select></label>
                    </div>
                    <div class="row"><button class="primary">평가액 기록</button></div>
                </form>
            </details>
        </section>
        <section class="panel stack">
            <h2>지갑 외 장부</h2>
            <div class="grid three">
                ${figure('누적 수익', money(f.incomeUsd))}
                ${figure('누적 지출', money(f.expensesUsd))}
                ${figure('별도 운영비', money(f.overheadUsd))}
            </div>
            <p class="muted">운영비에 구독료 ${money(f.subscriptionUsd)}와 인프라 ${money(f.infrastructureUsd)}가 포함됩니다. 운영비는 손익에서 제외됩니다.</p>
            <form class="row" data-finance="entry">
                <label>항목<select name="kind">${Object.entries(kinds).map(([k,v]) => `<option value="${k}">${v}</option>`).join('')}</select></label>
                <label>금액 (USD)<input name="usd" type="number" step="0.01" min="0.01" required></label>
                <button class="primary">장부에 추가</button>
            </form>
            <p class="muted">지갑 잔액에 반영된 수익과 지출은 다시 입력하지 마세요. 최초 $100 입금은 추가 원금에서 제외하세요.</p>
            ${table(['기록 시각','항목','금액','관리'], ledgerRows, '아직 장부에 추가한 항목이 없습니다.')}
        </section>
        <section class="panel stack">
            <div class="panel-head"><h2>일반 거래</h2><span class="muted">Etherscan · ${time(f.historyAsOf)}</span></div>
            <p class="muted">조회마다 최근 100건을 확인합니다. 실패한 송금도 직접 부담한 가스비는 기록됩니다.</p>
            ${table(['발생 시각','구분','처리','이동액','부담한 가스비','거래 해시'], transfers, f.historyAsOf ?
                '확인된 일반 거래가 없습니다.' : f.historyEnabled ? '아직 확인된 내역이 없습니다. 지갑을 조회하세요.' :
                '실제 모드에서 Etherscan API 키를 설정하면 거래를 조회할 수 있습니다.')}
        </section>
    </div>`;
    renderChart(root.querySelector('[data-chart]'), f);

    async function submit(button, path, body) {
        button.disabled = true;
        try {
            const updated = await api('/finance/'+path, body);
            await refresh();
            if (path === 'sync' && updated?.warning) toast(updated.warning, true);
            else toast(path === 'sync' ? '지갑 조회 완료' : '장부를 갱신했습니다.');
        } catch (error) { toast(error.message, true); }
        finally { button.disabled = false; }
    }
    for (const form of root.querySelectorAll('form[data-finance]')) {
        form.addEventListener('submit', event => {
            event.preventDefault();
            const body = Object.fromEntries(new FormData(form));
            if (body.basisUsd === '') body.basisUsd = null;
            submit(form.querySelector('button'), form.dataset.finance, body);
        });
    }
    for (const button of root.querySelectorAll('[data-void]')) {
        button.addEventListener('click', () => {
            if (confirm('이 금액을 집계에서 제외하고 취소 이력을 남길까요?'))
                submit(button, `entry/${button.dataset.void}/void`, {});
        });
    }
}
