import { api, bindRefresh, refresh, toast } from './shared.js';
import { overview, tasksView, agentView, ceoView, systemView, timelineView, jobForm, jobDetail, clock } from './views.js';
import { renderFinance } from './finance.js';
import { renderArchive } from './archive.js';

const $ = q => document.querySelector(q);
const nav = {
    home:['개요','실험 개요','M3 10 12 3l9 7v10H3ZM9 20v-7h6v7'],
    agents:['에이전트','에이전트 모니터','M5 7h14q2 0 2 2v9q0 2-2 2H5q-2 0-2-2V9q0-2 2-2ZM12 3v4m-4 5v2m8-2v2M1 12h2m18 0h2'],
    ceo:['CEO 기록','CEO 기록','M4 3h16v18H4ZM8 8h8M8 12h8M8 16h4'],
    tasks:['작업 큐','작업 큐','M2 7l10-5 10 5-10 5ZM2 12l10 5 10-5M2 17l10 5 10-5'],
    finance:['재무','재무','M3 20h18M6 16v-5m6 5V4m6 12V8'],
    timeline:['활동 기록','활동 기록','M2 12h5l3-9 4 18 3-9h5'],
    archive:['녹화 보관함','녹화 보관함','M3 5h11q2 0 2 2v10q0 2-2 2H3ZM16 10l6-4v12l-6-4'],
    system:['시스템','시스템 모니터','M3 3h18v14H3Zm5 18h8m-4 0v-4M7 8h2m3 0h5']
};
function icon(path) {
    return `<svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor"
        stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="${path}"/></svg>`;
}
$('nav').innerHTML=Object.entries(nav).map(([id,[label,,path]])=>`<a href="#${id}">${icon(path)}${label}</a>`).join('');
$('#refresh').insertAdjacentHTML('afterbegin',icon('M20 10A8 8 0 1 0 20 15M20 4v6h-6'));
$('#logout').insertAdjacentHTML('afterbegin',icon('M10 4H4v16h6m-1-8h12m-5-5 5 5-5 5'));
let state, request=0, stale;
const dialog=$('dialog');
function signout() {
    state=null;
    clearTimeout(stale);
    request++;
    dialog.close();
    $('#editor').replaceChildren();
    $('#content').replaceChildren();
    $('#shell').hidden=true;
    $('#auth').hidden=false;
    $('#login').reset();
    $('#login input').focus();
}
window.addEventListener('signedout',signout);
$('#login').onsubmit=async e=>{
    e.preventDefault();
    $('#login-error').textContent='';
    const button=e.submitter;
    button.disabled=true;
    try {
        await api('/login',{password:e.target.elements.password.value});
        e.target.reset();
        await refresh();
    } catch(err) { $('#login-error').textContent=err.message; }
    finally { button.disabled=false; }
};
$('#logout').onclick=async()=>{
    try { await api('/logout',{}); signout(); }
    catch(err) { toast(err.message,true); }
};
function offline() {
    $('#online').className='error';
    $('#online').textContent='연결 확인 실패';
}
window.addEventListener('offline',offline);
async function show() {
    if(!state) return;
    const [route,id]=location.hash.slice(1).split('/');
    const tab=Object.hasOwn(nav,route)?route:'home';
    const root=document.createElement('div');
    $('#content').replaceChildren(root);
    $('#title').textContent=nav[tab][1];
    document.title=nav[tab][1]+' · GPT Controller';
    for(const item of $('nav').children) {
        if(item.hash==='#'+tab) item.setAttribute('aria-current','page');
        else item.removeAttribute('aria-current');
    }
    const views={home:overview,tasks:tasksView,agents:agentView,ceo:ceoView,system:systemView,timeline:timelineView,
        finance:(el,s)=>renderFinance(el,s.finance),archive:(el,s)=>renderArchive(el,s.archive,s.events)};
    await views[tab](root,state,id);
}
window.onhashchange=()=>{ dialog.close(); show().catch(err=>toast(err.message,true)); window.scrollTo(0,0); };
bindRefresh(async()=>{
    const current=++request;
    $('#refresh').disabled=true;
    try {
        const s=await api('/state');
        if(current!==request) return;
        state=s;
        $('#shell').hidden=false;
        $('#auth').hidden=true;
        $('#mode').textContent=s.test?'TEST':'LIVE';
        $('#mode').className=s.test?'':'live';
        $('#updated').textContent='마지막 갱신 '+clock(s.now);
        $('#online').className=s.system.online?'ok':'error';
        $('#online').textContent=s.system.online?'노트북 연결됨':'Runner 응답 지연';
        clearTimeout(stale);
        stale=setTimeout(()=>{
            $('#online').className='warn';
            $('#online').textContent='연결 재확인 필요';
        },60000);
        $('#stop').textContent=s.stopped?'정지 해제':'비상 정지';
        $('#notice').hidden=!s.stopped;
        $('#notice').textContent='비상 정지 중입니다. 취소한 작업은 해제해도 재실행되지 않습니다. 외부 서비스의 처리 상태를 확인하세요.';
        await show();
    } catch(err) {
        if(!state) {
            signout();
            if(err.message!=='다시 로그인하세요.') $('#login-error').textContent=err.message;
        } else {
            offline();
            toast('마지막 갱신 시점의 화면입니다. '+err.message,true);
        }
    } finally { $('#refresh').disabled=false; }
});
$('#refresh').onclick=refresh;
$('#stop').onclick=async e=>{
    const resume=state.stopped, button=e.currentTarget;
    if(resume && !confirm('신규 실행 차단을 해제할까요?')) return;
    button.disabled=true;
    try {
        await api(resume?'/resume':'/stop',{});
        await refresh();
        toast(resume?'정지를 해제했습니다.':'실행 중단을 요청하고 신규 실행을 차단했습니다.');
    } catch(err) { toast('상태를 확인하세요. '+err.message,true); }
    finally { button.disabled=false; }
};

function open(title,html) {
    $('#dialog-title').textContent=title;
    $('#dialog-error').textContent='';
    $('#editor').innerHTML=html;
    dialog.showModal();
}
$('#close').onclick=()=>dialog.close();
dialog.onclose=()=>$('#editor').replaceChildren();
async function save(button,path,body) {
    if(button.disabled) return;
    button.disabled=true;
    try {
        await api(path,body);
        dialog.close();
        await refresh();
        toast('저장했습니다.');
    } catch(err) {
        if(dialog.open) $('#dialog-error').textContent=err.message;
        else toast(err.message,true);
    } finally { button.disabled=false; }
}
document.addEventListener('click',e=>{
    const btn=e.target.closest('button');
    if(!btn || !state) return;
    const d=btn.dataset;
    if('new' in d) {
        open('작업 추가',jobForm(state,d.new||'gpt'));
        const sel=$('#create select');
        (sel.onchange=()=>{
            $('#plan').hidden=sel.value!=='ceo';
            if($('#plan').hidden) $('#plan input').checked=false;
        })();
    }
    if(d.task) {
        const job=state.tasks.find(t=>t.id===d.task);
        if(job) open('작업 상세',jobDetail(state,job));
        else toast('작업 정보를 새로고침하세요.',true);
    }
    if(d.agent) location.hash='agents/'+d.agent;
    if(d.query) save(btn,'/usage/'+d.query+'/read',{});
    if(d.action) {
        if(d.action==='cancel' && !confirm('이 작업을 취소할까요? 이미 전달한 외부 요청은 별도로 확인하세요.')) return;
        save(btn,'/tasks/'+$('#job').dataset.id,{action:d.action,text:$('#out')?.value});
    }
});
document.addEventListener('submit',e=>{
    const form=e.target, agent=form.dataset.usage;
    if(!agent && !['create','note'].includes(form.id)) return;
    e.preventDefault();
    const fd=new FormData(form), data=Object.fromEntries(fd);
    if(agent) return save(e.submitter,'/usage/'+agent,{usedPercent:data.percent?Number(data.percent):null,
        resetAt:data.reset?new Date(data.reset).toISOString():null,window:data.window,estimate:fd.has('estimate')});
    if(form.id==='note') return save(e.submitter,'/notes',data);
    save(e.submitter,'/tasks',{agent:data.agent,goal:data.goal,priority:Number(data.priority),
        dependencies:fd.getAll('deps'),plan:fd.has('plan'),shareResults:fd.has('share'),dispatch:e.submitter.value==='dispatch'});
});
refresh();
