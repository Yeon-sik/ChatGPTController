import { esc, api } from './shared.js';
import { renderChart } from './finance.js';

const states = { PENDING:'등록', ASSIGNED:'배정', RUNNING:'실행 중', BLOCKED:'보류', COMPLETED:'완료', FAILED:'실패', CANCELLED:'취소' };
const kinds = { STRATEGY:'전략', DECISION:'의사결정', LESSON:'실패와 교훈', REPORT:'운영 보고서' };
const events = { ...states, ...kinds, COMMAND:'명령 생성', DELEGATION:'업무 위임', START:'서버 시작', CREATED:'실험 생성',
    SHUTDOWN:'서버 종료', ERROR:'오류', EMERGENCY:'비상 정지', RESUME:'정지 해제', RESULT:'결과 저장',
    ADMIN:'관리자 개입', DAILY:'일일 보고', USAGE:'사용량 기록', FILE_CREATED:'파일 생성', WALLET_TRANSACTION:'지갑 거래',
    CAPTURE_STARTED:'캡처 시작', BOOKMARK:'북마크', DISCORD_FAILURE:'Discord 알림 실패' };
const names = {ceo:'ChatGPT CEO',gpt:'ChatGPT Plus',claude:'Claude',gemini:'Gemini',admin:'관리자'};
const money = n => n == null ? 'UNKNOWN' : n.toLocaleString('en-US',{style:'currency',currency:'USD'});
const dt = t => t ? new Date(t).toLocaleString('ko-KR',{hour12:false}) : '—';
export const clock = t => new Date(t).toLocaleTimeString('en-GB',{hour12:false});
const duration = s => Math.floor(s/86400)+'일 '+Math.floor(s/3600%24)+'시간 '+Math.floor(s/60%60)+'분';
const status = key => `<span class="status ${key}">${states[key] || key}</span>`;
const empty = text => `<p class="muted empty">${text}</p>`;
const latest = list => [...list].sort((a,b)=>Date.parse(b.updatedAt)-Date.parse(a.updatedAt));
const byAgent = (s,id) => latest(s.tasks.filter(t=>t.agent === id));
const usage = u => u?.usedPercent == null ? 'UNKNOWN' : (u.source === 'ESTIMATE' ? '추정 ' : '') + u.usedPercent + '%';
function currentUsage(s,id) {
    const u=s.usage[id];
    if(s.usageFailures[id] || (u?.resetAt && Date.parse(u.resetAt)<=Date.parse(s.now)) ||
        (u?.source==='Claude Code statusLine' && Date.parse(s.now)-Date.parse(u.at)>1800000)) return 'UNKNOWN';
    return usage(u);
}
const agentOptions = (s,selected) => s.agents.map(a=>`<option value="${a.id}" ${a.id===selected?'selected':''}>${names[a.id]} · ${a.mode}</option>`).join('');
const option = ([key,value]) => `<option value="${key}">${value}</option>`;
const showTask = (job,label) => `<button class="link" data-task="${job.id}">${esc(label ?? job.goal)}</button>`;

function agentCard(s,a) {
    const list = byAgent(s,a.id), running = list.find(t=>t.status==='RUNNING');
    const pending = list.filter(t=>['PENDING','BLOCKED','ASSIGNED'].includes(t.status)).length;
    const plan = a.id === 'gemini' || a.mode === 'API' ? '' : ' '+a.account;
    return `<button class="agent panel" data-agent="${a.id}">
        <span class="agent-name"><span class="provider ${a.id}">${a.id==='ceo'?'C':a.id==='claude'?'A':'G'}</span>${esc(a.name + plan)}</span>
        <span class="row">${running?status('RUNNING'):status(s.stopped?'정지':'대기')}<span class="muted">${a.mode}</span></span>
        <span class="task-name">${running?esc(running.goal):'대기 작업 '+pending+'건'}</span>
        <span class="usage">사용량 <b>${currentUsage(s,a.id)}</b></span>
    </button>`;
}

function queue(list,all=false) {
    if (!list.length) return empty('표시할 작업이 없습니다.');
    return `<div class="table-wrap"><table class="jobs"><thead><tr><th>상태</th><th>작업 목표</th><th>담당</th>
        <th>우선순위</th><th>시작 시각</th><th>수정 시각</th></tr></thead><tbody>
        ${list.map(t=>`<tr><td>${status(t.status)}</td><td>${showTask(t)}${all?'<small>'+t.id.slice(0,8)+' · '+names[t.creator]+' 생성</small>':''}</td>
            <td>${names[t.agent]}</td><td>${t.priority} / 5</td><td>${t.startedAt ? clock(t.startedAt):'—'}</td>
            <td>${all?dt(t.updatedAt):clock(t.updatedAt)}</td></tr>`).join('')}</tbody></table></div>`;
}

function timeline(list,full=false) {
    return !list.length ? empty('해당 조건의 활동이 없습니다.') : `<ol class="timeline">${list.map(e=>`
        <li class="${esc(e.type)}"><time title="${dt(e.at)}">${full?dt(e.at):clock(e.at)}</time>
        <div><strong>${esc(events[e.type]||e.type)}${e.agent?' · '+esc(names[e.agent]||e.agent):''}</strong>
        <small>${esc(e.detail)} ${e.taskId?showTask({id:e.taskId},e.taskId.slice(0,8)):''}</small></div>
        ${full?'<small>#'+e.id+'</small>':''}</li>`).join('')}</ol>`;
}

const metric = (label,value) => `<div class="metric"><span class="label">${label}</span><div class="value">${value}</div></div>`;
export function overview(root,s) {
    const f=s.finance, tasks=latest(s.tasks), active=tasks.filter(t=>!['CANCELLED','FAILED','COMPLETED'].includes(t.status));
    const running=active.filter(t=>t.status==='RUNNING').length;
    root.innerHTML = `<div class="overview stack">
        <div class="panel-head summary"><span>실험 시작 ${dt(s.startedAt)} · ${duration((Date.parse(s.now)-Date.parse(s.startedAt))/1000)} 경과</span>
            <span>에이전트 ${running} / ${s.agents.length} 실행 중</span></div>
        <section class="agents">${s.agents.map(a=>agentCard(s,a)).join('')}</section>
        <div class="middle">
            <section class="panel stack portfolio">
                <div class="panel-head"><h2>자산 추이 <span class="muted">USD</span></h2><a href="#finance">재무 관리</a></div>
                <div class="stats">${metric('초기 자본',money(f.initialUsd))}${metric('평가 자산',money(f.assetsUsd))}
                ${metric('순손익',money(f.netUsd))}${metric('수익률',f.roiPercent==null?'UNKNOWN':f.roiPercent.toFixed(2)+'%')}</div>
                <div id="chart" class="${f.daily.length?'':'no-chart'}"></div>
                <div class="row meta">지갑 외 수익 ${money(f.incomeUsd)} · 지출 ${money(f.expensesUsd)} · 별도 운영비 ${money(f.overheadUsd)}</div>
            </section>
            <section class="panel recent"><div class="panel-head"><h2>최근 활동</h2><a href="#timeline">전체 보기</a></div>
                ${timeline(s.events.filter(e=>e.type!=='ADMIN').slice(0,5))}</section>
        </div>
        <section class="panel stack queue"><div class="panel-head"><h2>작업 큐 <span class="muted">실행 ${running} · 대기 ${active.length-running}</span></h2>
            <div class="row"><a href="#tasks">전체 보기</a><button class="primary" data-new>작업 추가</button></div></div>
            ${queue((active.length?active:tasks).slice(0,6))}</section></div>`;
    renderChart(root.querySelector('#chart'),f);
}

export function tasksView(root,s) {
    root.innerHTML = `<section class="panel stack"><div class="panel-head"><h2>전체 작업 ${s.tasks.length}건</h2>
        <button class="primary" data-new>작업 추가</button></div>
        <div class="row"><select aria-label="진행 상태" id="filter"><option value="">전체 상태</option>${Object.entries(states).map(option).join('')}</select>
        <select aria-label="담당자" id="assignee"><option value="">전체 담당자</option>${agentOptions(s)}</select></div>
        <div id="list"></div></section>`;
    const render = () => {
        const filter=root.querySelector('#filter').value, who=root.querySelector('#assignee').value;
        root.querySelector('#list').innerHTML=queue(latest(s.tasks).filter(t=>(!filter || filter===t.status) && (!who || who===t.agent)),true);
    };
    root.querySelectorAll('select').forEach(el=>el.onchange=render);
    render();
}

export function agentView(root,s,id) {
    const a=s.agents.find(x=>x.id===id)||s.agents[0], list=byAgent(s,a.id), u=s.usage[a.id];
    const last=list[0], current=list.find(t=>t.status==='RUNNING');
    const confirmed=list.find(t=>t.runMode==='API' && t.status==='COMPLETED');
    const failed=list.filter(t=>t.failures.length);
    const activity=[last?.updatedAt,u?.at].filter(Boolean).sort((x,y)=>Date.parse(y)-Date.parse(x))[0];
    root.innerHTML=`<div class="stack"><div class="agents">${s.agents.map(x=>agentCard(s,x)).join('')}</div>
      <div class="grid two"><section class="panel stack"><div class="panel-head"><h2>${names[a.id]}</h2>
        <button data-new="${a.id}">작업 추가</button></div>
        <dl><dt>계정 설정</dt><dd>${esc(a.account)} · ${a.mode}</dd><dt>모델</dt><dd>${esc(a.model||'UNKNOWN')}</dd>
        <dt>연결 확인</dt><dd>${a.mode==='TEST'?'로컬 테스트':a.mode==='MANUAL'?'수동 처리 · UNKNOWN':confirmed?'마지막 API 성공 '+dt(confirmed.updatedAt):'API 구성됨 · 현재 연결 UNKNOWN'}</dd>
        <dt>현재 작업</dt><dd>${current?showTask(current):'없음'}</dd><dt>시작 시각</dt><dd>${dt(current?.startedAt)}</dd>
        <dt>마지막 활동</dt><dd>${dt(activity)}</dd><dt>완료 / 실패 이력</dt><dd>${list.filter(t=>t.status==='COMPLETED').length}건 / ${failed.length}건</dd></dl>
        ${failed.slice(0,4).map(j=>`<div>${showTask(j)}<small>${esc(j.failures.at(-1))}</small></div>`).join('')}
      </section>
      <section class="panel stack"><div class="panel-head"><h2>사용량 ${currentUsage(s,a.id)}</h2>
        ${a.canReadUsage?`<button data-query="${a.id}" ${s.stopped?'disabled':''}>사용량 조회</button>`:''}</div>
        ${s.usageFailures[a.id]?'<p class="warn">최근 조회 실패 · '+dt(s.usageFailures[a.id])+'</p>':''}
        <dl><dt>마지막 기록</dt><dd>${usage(u)}</dd><dt>출처 / 구간</dt><dd>${esc(u?.source||'UNKNOWN')} · ${esc(u?.window||'—')}</dd>
        <dt>기록 시각</dt><dd>${dt(u?.at)}</dd><dt>초기화 예정</dt><dd>${u?.resetAt?dt(u.resetAt):'UNKNOWN'}</dd></dl>
        <details><summary>사용량 직접 기록</summary><form data-usage="${a.id}" class="stack">
        <label>확인 구간<input name="window" required maxlength="60" placeholder="예) Codex 5시간"></label>
        <div class="row"><label>사용률 (%)<input name="percent" type="number" min="0" max="100" step="any"></label>
        <label>초기화 시각<input type="datetime-local" name="reset"></label></div>
        <label class="check"><input type="checkbox" name="estimate">추정값으로 표시</label><button>사용량 저장</button></form></details>
      </section></div><section class="panel stack"><h2>작업과 세션 기록</h2>${queue(list,true)}</section></div>`;
    root.querySelector('[data-agent="'+a.id+'"]').setAttribute('aria-pressed','true');
}

export function ceoView(root,s) {
    const notes=[...s.notes].reverse(), strategy=notes.find(n=>n.kind==='STRATEGY');
    const orders=latest(s.tasks.filter(t=>t.agent==='ceo'||t.creator==='ceo'));
    root.innerHTML=`<div class="stack"><div class="grid two"><section class="panel stack">
        <div class="panel-head"><h2>현재 전략</h2><button class="primary" data-new="ceo">CEO 명령</button></div>
        <p class="preserve">${esc(strategy?.text||'등록된 전략이 없습니다.')}</p><span class="muted">${dt(strategy?.at)}</span>
        <h3>담당자별 미완료 작업</h3>${s.agents.map(a=>`<div class="panel-head"><span>${names[a.id]}</span><b>${byAgent(s,a.id).filter(t=>['ASSIGNED','RUNNING','BLOCKED','PENDING'].includes(t.status)).length}건</b></div>`).join('')}
    </section><form id="note" class="panel stack"><h2>운영 기록 추가</h2><label>종류<select name="kind">${Object.entries(kinds).map(option).join('')}</select></label>
      <label>내용<textarea name="text" required maxlength="5000" rows="5" placeholder="전략을 저장하면 이전 버전도 이력에 남습니다."></textarea></label>
      <button>기록 저장</button></form></div>
      <section class="panel stack"><h2>명령과 위임 결과</h2>${queue(orders,true)}</section>
      <section class="panel stack"><h2>전략 변경과 운영 이력</h2>${notes.map(n=>`<article><h3>${kinds[n.kind]} · ${dt(n.at)}</h3><p class="preserve">${esc(n.text)}</p></article>`).join('')||empty('첫 기록을 추가하세요.')}</section></div>`;
}

export function systemView(root,s) {
    const m=s.system, a=s.archive, d=s.discord;
    const gb=b=>b==null?'UNKNOWN':(b/1e9).toFixed(2)+' GB';
    const enabled=b=>b?'사용 설정됨':'해제됨';
    root.innerHTML=`<div class="grid two"><section class="panel stack"><h2>실험 노트북</h2>
        <dl><dt>CPU 사용률</dt><dd>${m.cpu==null?'UNKNOWN':m.cpu+'%'}</dd><dt>메모리</dt><dd>${gb(m.ramUsed)} / ${gb(m.ramTotal)}</dd>
        <dt>저장 디스크</dt><dd>${gb(m.diskUsed)} / ${gb(m.diskTotal)}</dd><dt>네트워크 인터페이스</dt><dd>${m.network?'활성':'비활성'}</dd>
        <dt>시스템 가동 시간</dt><dd>${duration(m.uptime)}</dd><dt>Runner 연결 확인</dt><dd>${dt(m.heartbeat)}</dd></dl>
        <h3>관련 프로세스</h3><p>${m.processes.map(p=>esc(p.name)+' (PID '+p.pid+')').join(', ')||'감지되지 않음'}</p>
        <p class="muted">실행 파일 이름으로 확인합니다. 브라우저 세션과 API 호출은 별도 프로세스로 구분되지 않습니다.</p></section>
        <section class="panel stack"><h2>저장소와 알림</h2><dl><dt>Drive 폴더</dt><dd>${gb(a.driveUsedBytes)} / ${gb(a.driveQuotaBytes)}</dd>
        <dt>Discord 실험 표시</dt><dd>${enabled(d.presenceEnabled)}</dd><dt>Webhook</dt><dd>${enabled(d.webhookEnabled)}</dd></dl>
        <p class="muted">실험 표시를 켜면 기존 데스크톱 앱이 상태를 전달합니다. Drive는 전용 폴더의 로컬 파일 기준입니다.</p>
        <a href="#archive">보관함 열기</a></section></div>`;
}

export function timelineView(root,s) {
    const types=[...new Set([...Object.keys(events),...s.events.map(e=>e.type)])];
    root.innerHTML=`<section class="panel stack"><form id="filters" class="row">
        <label>에이전트<select name="agent"><option value="">전체</option>${agentOptions(s)}</select></label>
        <label>이벤트 유형<input name="type" list="types" placeholder="전체"><datalist id="types">${types.map(t=>`<option value="${esc(t)}">${esc(events[t]||t)}</option>`).join('')}</datalist></label>
        <label>시작<input name="from" type="date"></label><label>종료<input name="to" type="date"></label>
        <button class="primary">조회</button></form>
        <div class="panel-head"><span id="count"></span><div class="row"><a id="json">JSON 내보내기</a><a id="csv">CSV 내보내기</a></div></div>
        <div id="history"></div><button id="older" hidden>이전 활동 보기</button></section>`;
    const filter=root.querySelector('form'), more=root.querySelector('#older');
    let query='', last;
    async function load(append=false) {
        const p=new URLSearchParams(new FormData(filter));
        for(const key of ['from','to']){
            const date=p.get(key);
            if(!date) p.delete(key);
            else p.set(key,new Date(date+(key==='from'?'T00:00:00':'T23:59:59.999')).toISOString());
        }
        const q=append?query:p.toString();
        const result=await api('/events?'+q+(append?'&before='+last:''));
        if(!filter.isConnected) return;
        query=q;
        for(const ext of ['csv','json']) root.querySelector('#'+ext).href='/api/events?'+q+'&format='+ext;
        root.querySelector('#count').textContent=result.length+'건 · 내보내기 최대 100,000건';
        root.querySelector('#history').innerHTML=timeline(result,true);
        last=result.at(-1)?.id;
        more.hidden=result.length<500;
    }
    filter.onsubmit=e=>{e.preventDefault();load().catch(err=>root.querySelector('#count').textContent=err.message);};
    more.onclick=()=>load(true).catch(err=>root.querySelector('#count').textContent=err.message);
    return load();
}

export function jobForm(s,id) {
    return `<form id="create" class="stack"><label>담당 에이전트<select name="agent">${agentOptions(s,id)}</select></label>
        <label>목표<textarea name="goal" required maxlength="2000" rows="4" placeholder="실행할 작업을 입력하세요. 비밀 정보는 입력하지 마세요."></textarea></label>
        <label>우선순위<select name="priority">${[5,4,3,2,1].map(n=>`<option ${n===3?'selected':''} value="${n}">${n} ${n===5?'· 가장 높음':''}</option>`).join('')}</select></label>
        ${s.tasks.length?`<details><summary>선행 작업 선택</summary><div class="deps">${latest(s.tasks).filter(t=>t.status!=='CANCELLED').map(t=>`<label class="check"><input type="checkbox" name="deps" value="${t.id}">${t.id.slice(0,8)} · ${esc(t.goal.slice(0,70))}</label>`).join('')}</div>
        <label class="check"><input type="checkbox" name="share">선행 결과를 담당 API에 함께 전송</label></details>`:''}
        <label class="check" id="plan"><input type="checkbox" name="plan">CEO가 최대 4건을 자동 위임하고 실행</label>
        <p class="muted">${s.test?'테스트 모드는 로컬 실행과 위임만 검증합니다.':'API 실행 시 요금이 발생할 수 있습니다. MANUAL은 공식 앱에서 직접 처리합니다.'}</p>
        <div class="row"><button value="save">대기열에 저장</button><button class="primary" value="dispatch" ${s.stopped?'disabled':''}>배정 및 실행</button></div></form>`;
}
export function jobDetail(s,j) {
    const manual=!s.agents.find(a=>a.id===j.agent).canRun;
    const action=(type,title)=>`<button data-action="${type}">${title}</button>`;
    return `<div class="stack" id="job" data-id="${j.id}">${status(j.status)}<p class="preserve">${esc(j.goal)}</p>
        <dl><dt>작업 ID</dt><dd>${j.id}</dd><dt>생성자 → 담당</dt><dd>${names[j.creator]} → ${names[j.agent]}</dd>
        <dt>생성</dt><dd>${dt(j.createdAt)}</dd><dt>시작</dt><dd>${dt(j.startedAt)}</dd><dt>수정</dt><dd>${dt(j.updatedAt)}</dd>
        <dt>선행 작업</dt><dd>${j.dependencies.map(id=>showTask({id},id.slice(0,8))).join(' ')||'없음'}</dd>
        <dt>배정 환경</dt><dd>${esc(j.assignedMode||'미배정')} ${esc(j.assignedModel)}</dd>
        <dt>세션 / 응답 ID</dt><dd>${esc(j.sessionId||'UNKNOWN')}</dd></dl>
        ${j.error?'<p class="warn">'+esc(j.error)+'</p>':''}
        ${j.failures.length?'<details><summary>실패 이력</summary>'+j.failures.map(esc).join('<br>')+'</details>':''}
        ${j.result?`<pre>${esc(j.result)}</pre><a href="${esc(j.resultPath)}">결과 파일 다운로드</a>`:''}
        ${manual && j.status==='RUNNING'?`<label>수동 처리 결과 또는 실패 이유<textarea id="out" rows="5" maxlength="24000"></textarea></label>
        ${j.plan?'<small>위임 형식 [{"agent":"gpt","goal":"업무 목표","priority":3}] · 최대 4건</small>':''}`:''}
        <div class="row">
        ${!s.stopped && ['PENDING','FAILED','BLOCKED'].includes(j.status) && !j.queued?action('dispatch','배정 및 실행'):''}
        ${manual && j.status==='ASSIGNED'?action('start','수동 작업 시작'):''}
        ${manual && j.status==='RUNNING'?action('complete','결과 등록')+action('fail','실패 기록'):''}
        ${!['CANCELLED','COMPLETED'].includes(j.status)?action('cancel','작업 취소'):''}</div></div>`;
}
