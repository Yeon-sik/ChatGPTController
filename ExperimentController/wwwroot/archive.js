import {api, refresh, esc, toast} from './shared.js';

const states = {
    CAPTURING: '기록 중', REVIEW: '로컬 검토 대기', APPROVED: '검토 완료',
    INTERRUPTED: '비정상 종료', FAILED: '중단 또는 실패', MISSING: '파일 누락',
    CHECK_FILE: '파일 확인 필요', NONE: '미전송', COPYING: '복사 중',
    STAGED: '폴더 복사 완료', UNKNOWN: 'UNKNOWN'
};
const kinds = {VIDEO: '녹화', SCREENSHOT: '스크린샷', REPORT: '일별 집계'};
const time = v => v ? new Date(v).toLocaleString('ko-KR', {hour12: false}) : '—';
const bytes = n => {
    if (n == null) return 'UNKNOWN';
    const index = Math.min(4, Math.floor(Math.log10(Math.max(1, n)) / 3));
    return `${(n / 1000 ** index).toLocaleString('ko-KR', {maximumFractionDigits: 2})} ${['B', 'KB', 'MB', 'GB', 'TB'][index]}`;
};

function mediaRow(item, driveReady) {
    const approved = item.state === 'APPROVED';
    const upload = approved && driveReady && ['NONE', 'FAILED', 'MISSING'].includes(item.driveState);
    const sync = driveReady && item.driveState === 'STAGED';
    const manual = item.cloudCheckedAt
        ? `관리자 확인 · ${item.cloudSynced ? '동기화 완료' : '동기화 실패'}<br>${time(item.cloudCheckedAt)}`
        : (sync ? '클라우드 미확인' : '');
    return `<tr>
        <td>${kinds[item.kind]} ${item.eventId ? ' · #' + item.eventId : ''}
            <br><small class="muted">${esc(item.filename)}</small></td>
        <td>${time(item.startedAt)}<br><span class="muted">${time(item.endedAt)}</span></td>
        <td>${bytes(item.sizeBytes)}</td>
        <td>${states[item.state]}<br><span class="muted">${states[item.driveState]}</span>
            ${manual ? `<br><small>${manual}</small>` : ''}</td>
        <td><div class="row">
            ${approved ? `<a href="/api/archive/${item.id}/download" download>다운로드</a>` : '—'}
            ${upload ? `<button data-stage="${item.id}">Drive 복사</button>` : ''}
            ${sync ? `<details><summary>동기화 결과 기록</summary>
                <button data-sync="${item.id}" value="ok">완료 확인</button>
                <button data-sync="${item.id}" value="failed">실패 확인</button>
            </details>` : ''}
        </div></td>
    </tr>`;
}

function label(mark, items) {
    const video = items.find(i => i.id === mark.recordingId);
    if (!video) return '';
    const seconds = Math.max(0, Math.floor((Date.parse(mark.at) - Date.parse(video.startedAt)) / 1000));
    const offset = Math.floor(seconds / 60) + ':' + String(seconds % 60).padStart(2, '0');
    return ` · ${time(video.startedAt)} 녹화 +${offset}`;
}

export function renderArchive(root, a, events) {
    const driveReady = a.driveConfigured && !a.driveError;
    const captureNote = a.testMode
        ? (a.captureEnabled ? '테스트 패턴만 기록합니다. 화면과 오디오는 수집하지 않습니다.' :
            '테스트 패턴을 기록하려면 노트북에서 EXP_FFMPEG_PATH를 설정하세요.')
        : (a.captureEnabled ? '지정 영역만 최대 30분간 녹화합니다. 시작 전에 알림과 민감한 창을 닫으세요.' :
            '노트북에서 FFmpeg 경로와 캡처 영역을 설정하세요.');
    root.innerHTML = `<div class="stack">
        <div class="grid two">
            <section class="panel stack">
                <div class="panel-head"><h2>구간 녹화</h2><span>${a.recording ? '녹화 중' : '대기'}</span></div>
                <p class="muted">${captureNote}</p>
                <label>관련 활동
                    <select id="archive-event"><option value="">연결하지 않음</option>
                        ${events.map(e => `<option value="${e.id}">#${e.id} · ${time(e.at)} · ${esc(e.type)}${e.agent ? ' · ' + esc(e.agent) : ''}</option>`).join('')}
                    </select>
                </label>
                <div class="row">
                    <button class="${a.recording ? 'danger' : 'primary'}" id="archive-record" ${!a.recording && !a.captureEnabled ? 'disabled' : ''}>
                        ${a.recording ? '녹화 종료' : '녹화 시작'}
                    </button>
                    <button id="archive-shot" ${a.captureEnabled ? '' : 'disabled'}>스크린샷 저장</button>
                </div>
                <form id="archive-mark" class="row">
                    <label>북마크 메모<input name="note" maxlength="120" placeholder="선택한 활동에 메모 추가"></label>
                    <button>북마크 추가</button>
                </form>
            </section>
            <section class="panel stack">
                <h2>일별 보고서</h2>
                <p class="muted">노트북의 날짜를 기준으로 활동 유형별 건수를 집계합니다. 입력한 내용은 제외합니다.</p>
                <form id="archive-report" class="row">
                    <label>집계 날짜<input type="date" name="date" min="2000-01-01" value="${a.localDate}" max="${a.localDate}" required></label>
                    <button>보고서 생성</button>
                </form>
                <h3>Google Drive 전용 폴더</h3>
                <strong>${bytes(a.driveUsedBytes)} / ${bytes(a.driveQuotaBytes)}</strong>
                <p class="muted">${a.testMode ? '테스트 모드에서는 Drive 전송을 차단합니다.' :
                    esc(a.driveError || (driveReady ? '클라우드 동기화 결과는 Drive 앱에서 확인하세요.' : '노트북에서 EXP_DRIVE_FOLDER를 설정하세요.'))}</p>
            </section>
        </div>
        <section class="panel stack">
            <div class="panel-head"><h2>보관 파일</h2><span class="muted">${a.items.length}건</span></div>
            <p class="muted">캡처 파일은 노트북의 archive/review에서 검토하세요. 노출할 정보가 없는 파일만 archive/approved로 옮긴 뒤 새로고침하세요.</p>
            ${a.items.length ? `<div class="table-wrap"><table>
                <thead><tr><th>종류 · 활동</th><th>시작 / 종료</th><th>크기</th><th>로컬 / Drive</th><th>파일 관리</th></tr></thead>
                <tbody>${a.items.map(item => mediaRow(item, driveReady)).join('')}</tbody>
            </table></div>` : '<p>아직 저장한 파일이 없습니다.</p>'}
        </section>
        <section class="panel stack">
            <h2>북마크</h2>
            ${a.bookmarks.map(mark => `<p><strong>#${mark.eventId} ${esc(mark.note)}</strong> <span class="muted">${time(mark.at)}${label(mark,a.items)}</span></p>`).join('') ||
            '<p class="muted">관련 활동을 선택한 뒤 북마크를 추가하면 해당 녹화의 위치도 표시됩니다.</p>'}
        </section>
    </div>`;

    const find = selector => root.querySelector(selector);
    const selection = () => Number(find('#archive-event').value) || null;
    const send = async (button, path, body, message) => {
        button.disabled = true;
        try {
            await api('/archive/' + path, body);
            toast(message);
            await refresh();
        } catch (e) {
            toast(e.message, true);
            button.disabled = false;
        }
    };
    find('#archive-record').onclick = e => {
        if (a.recording) return send(e.currentTarget, 'stop', {}, '녹화 결과를 확인하세요.');
        if (a.testMode || confirm('캡처 영역에 비밀번호, 지갑, 인증 정보가 없습니까? 녹화를 시작합니다.'))
            return send(e.currentTarget, 'start', {eventId: selection()}, '녹화를 요청했습니다.');
    };
    find('#archive-shot').onclick = e => {
        if (a.testMode || confirm('민감한 창을 닫고 지정 영역을 캡처할까요?'))
            return send(e.currentTarget, 'screenshot', {eventId: selection()}, '스크린샷 저장 결과를 확인하세요.');
    };
    find('#archive-mark').onsubmit = e => {
        e.preventDefault();
        if (!selection()) return toast('먼저 관련 활동을 선택하세요.', true);
        send(e.currentTarget.querySelector('button'), 'bookmark',
            {eventId: selection(), note: e.currentTarget.elements.note.value}, '북마크를 추가했습니다.');
    };
    find('#archive-report').onsubmit = e => {
        e.preventDefault();
        send(e.currentTarget.querySelector('button'), 'report',
            {date: e.currentTarget.elements.date.value}, '보고서를 저장했습니다.');
    };
    root.querySelectorAll('[data-stage]').forEach(button => button.onclick = () => {
        if (confirm('검토를 마친 파일을 Google Drive 동기화 폴더로 복사할까요?'))
            send(button, button.dataset.stage + '/upload', {}, '복사를 마쳤습니다. Drive 앱에서 동기화를 확인하세요.');
    });
    root.querySelectorAll('[data-sync]').forEach(button => button.onclick = () => {
        if (confirm('Drive 앱에서 확인한 내용을 관리자 기록으로 저장할까요?'))
            send(button, button.dataset.sync + '/sync', {synced: button.value === 'ok'}, '동기화 확인 결과를 기록했습니다.');
    });
}
