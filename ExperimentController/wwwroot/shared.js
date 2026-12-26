let csrf = '', reload, messageTimer;
export const esc = value => String(value ?? '').replace(/[&<>"']/g, c => ({
    '&':'&amp;', '<':'&lt;', '>':'&gt;', '"':'&quot;', "'":'&#39;'
})[c]);
export function bindRefresh(fn) { reload = fn; }
export function refresh() { return reload(); }
export function toast(message, error = false) {
    const el = document.querySelector('#toast');
    el.hidden = false;
    el.classList.toggle('error', error);
    el.textContent = message;
    clearTimeout(messageTimer);
    messageTimer = setTimeout(() => { el.hidden = true; }, 4000);
}
export async function api(path, body) {
    const post = body !== undefined;
    const response = await fetch('/api' + path, {
        method:post ? 'POST':'GET',
        headers:post ? {'Content-Type':'application/json','X-Experiment':'1','X-CSRF':csrf} : {},
        body:post ? JSON.stringify(body) : undefined,
        signal:AbortSignal.timeout(path.endsWith('/upload') ? 3600000 : 45000)
    });
    if (response.status === 401) {
        csrf = '';
        window.dispatchEvent(new Event('signedout'));
        throw Error(path === '/login' ? '관리자 비밀번호를 확인하세요.' : '다시 로그인하세요.');
    }
    if (response.status === 429) throw Error('로그인 시도가 많습니다. 1분 뒤 다시 시도하세요.');
    csrf = response.headers.get('X-CSRF') ?? csrf;
    const raw = await response.text();
    const result = raw && response.headers.get('Content-Type')?.includes('json') ? JSON.parse(raw) : null;
    if (!response.ok) throw Error(result?.message || '요청 실패 (' + response.status + ') · 새로고침 후 다시 시도하세요.');
    return result;
}
