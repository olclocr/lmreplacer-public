// State
let promptsData = [];
let currentPrompt = null;
let forumPage = 1;
let currentForumPostId = null;
let suppressForumHistoryUpdate = false;
let manualData = null;
let hubConfig = null;
let activeModelId = null;

// [Phase 3] 판독계 메타데이터 - 동적으로 API에서 로드
let deptMap = {};
let deptClassMap = {};
let deptIconMap = {};
const safeRendering = window.LmrSafeRendering;
const promptFiltering = window.LmrPromptFiltering;
if (!promptFiltering) {
    throw new Error('LmrPromptFiltering must be loaded before app_v2.js.');
}

if (!safeRendering) {
    throw new Error('LmrSafeRendering must be loaded before app_v2.js.');
}

function lockBodyScroll() {
    document.body.style.overflow = 'hidden';
}

function unlockBodyScroll() {
    document.body.style.overflow = '';
}

function getForumFilters() {
    return {
        title: document.getElementById('filterForumTitle')?.value.trim() || '',
        author: document.getElementById('filterForumAuthor')?.value.trim() || '',
        promptTitle: document.getElementById('filterForumPromptTitle')?.value.trim() || '',
        promptDepartment: document.getElementById('filterForumPromptDepartment')?.value || '',
        promptCreator: document.getElementById('filterForumPromptCreator')?.value.trim() || ''
    };
}

function setForumFilters(filters = {}) {
    const titleEl = document.getElementById('filterForumTitle');
    const authorEl = document.getElementById('filterForumAuthor');
    const promptTitleEl = document.getElementById('filterForumPromptTitle');
    const promptDeptEl = document.getElementById('filterForumPromptDepartment');
    const promptCreatorEl = document.getElementById('filterForumPromptCreator');

    if (titleEl) titleEl.value = filters.title || '';
    if (authorEl) authorEl.value = filters.author || '';
    if (promptTitleEl) promptTitleEl.value = filters.promptTitle || '';
    if (promptDeptEl) promptDeptEl.value = filters.promptDepartment || '';
    if (promptCreatorEl) promptCreatorEl.value = filters.promptCreator || '';
}

function getCurrentView() {
    if (!manualView.classList.contains('hidden')) return 'manual';
    if (!forumView.classList.contains('hidden')) return 'forum';
    if (!forumDetailView.classList.contains('hidden')) return 'forum-detail';
    return 'prompts';
}

function syncStateToUrl(action = 'replace') {
    if (suppressForumHistoryUpdate) return;

    const params = new URLSearchParams();
    const view = getCurrentView();
    params.set('view', view);

    // Global Filters
    const query = searchInput?.value.trim() || '';
    const activeDept = document.getElementById('deptFilter')?.querySelector('.active')?.getAttribute('data-filter') || 'all';
    const activeSort = document.getElementById('sortFilter')?.querySelector('.active')?.getAttribute('data-sort') || 'newest';

    if (query) params.set('q', query);
    if (activeDept !== 'all') params.set('dept', activeDept);
    if (activeSort !== 'newest') params.set('sort', activeSort);

    // Forum Specifics
    if (view === 'forum' || view === 'forum-detail') {
        const filters = getForumFilters();
        if (forumPage > 1) params.set('f_page', String(forumPage));
        if (filters.title) params.set('f_title', filters.title);
        if (filters.author) params.set('f_author', filters.author);
        if (filters.promptTitle) params.set('f_p_title', filters.promptTitle);
        if (filters.promptDepartment) params.set('f_p_dept', filters.promptDepartment);
        if (filters.promptCreator) params.set('f_p_creator', filters.promptCreator);
        
        if (view === 'forum-detail' && currentForumPostId) {
            params.set('post', currentForumPostId);
        }
    }

    const newUrl = `${window.location.pathname}?${params.toString()}`;
    if (action === 'push') {
        history.pushState({ view, forumPage, currentForumPostId }, '', newUrl);
    } else {
        history.replaceState({ view, forumPage, currentForumPostId }, '', newUrl);
    }
}

async function restoreStateFromUrl() {
    const params = new URLSearchParams(window.location.search);
    const view = params.get('view') || 'prompts';
    const q = params.get('q') || '';
    const dept = params.get('dept') || 'all';
    const sort = params.get('sort') || 'newest';

    suppressForumHistoryUpdate = true;

    // Apply Global Filters
    if (searchInput) searchInput.value = q;
    
    const deptBtn = document.querySelector(`#deptFilter li[data-filter="${dept}"]`);
    if (deptBtn) {
        deptFilters.forEach(el => el.classList.remove('active'));
        deptBtn.classList.add('active');
    }

    const sortBtn = document.querySelector(`#sortFilter li[data-sort="${sort}"]`);
    if (sortBtn) {
        sortFilters.forEach(el => el.classList.remove('active'));
        sortBtn.classList.add('active');
    }

    // Restore View
    if (view === 'prompts') {
        showGrid();
        applyFilters();
    } else if (view === 'manual') {
        showManual();
    } else if (view === 'forum' || view === 'forum-detail') {
        forumPage = Number(params.get('f_page') || 1);
        const fFilters = {
            title: params.get('f_title') || '',
            author: params.get('f_author') || '',
            promptTitle: params.get('f_p_title') || '',
            promptDepartment: params.get('f_p_dept') || '',
            promptCreator: params.get('f_p_creator') || ''
        };
        setForumFilters(fFilters);
        const postId = params.get('post');

        if (view === 'forum-detail' && postId) {
            showForum({ page: forumPage, skipHistory: true, skipLoad: true });
            await loadForumPosts(forumPage, { skipHistory: true });
            await openForumDetail(postId, { pushHistory: false });
        } else {
            showForum({ page: forumPage, skipHistory: true });
        }
    }

    suppressForumHistoryUpdate = false;
}

// DOM Elements
async function executeTest() {
    if (!currentPrompt) return;
    const input = document.getElementById('testInput')?.value;
    const resultEl = document.getElementById('testResult');
    const btn = document.getElementById('btnRunTest');

    setElementText(resultEl, "AI 응답 요청 중...");
    if (btn) btn.disabled = true;

    try {
        const resp = await fetch('/api/prompts/test', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({
                creator_id: currentPrompt.creator,
                prompt_id: currentPrompt.id,
                input_text: input
            })
        });

        let data;
        let isJson = false;
        const contentType = resp.headers.get("content-type");

        if (contentType && contentType.includes("application/json")) {
            try {
                data = await resp.json();
                isJson = true;
            } catch (pE) {
                console.error("JSON parse error", pE);
            }
        }

        if (!isJson) {
            const rawText = await resp.text();
            if (resp.ok) {
                setElementText(resultEl, rawText);
            } else {
                setElementText(resultEl, `서버 오류 (${resp.status}): ${rawText}`);
            }
            return;
        }

        if (resp.ok) {
            setElementText(resultEl, data.result || "결과가 반환되지 않았습니다.");
        } else {
            const errMsg = data.message || data.error || data.detail || "알 수 없는 오류가 발생했습니다.";
            setElementText(resultEl, `에러 (${resp.status}): ${errMsg}`);
        }
    } catch (e) {
        setElementText(resultEl, "네트워크 오류: " + e.message);
    } finally {
        if (btn) btn.disabled = false;
    }
}

const grid = document.getElementById('promptsGrid');
const modal = document.getElementById('detailModal');
const closeModalBtn = document.getElementById('closeModal');
const deptFilters = document.getElementById('deptFilter').querySelectorAll('li');
const sortFilters = document.getElementById('sortFilter').querySelectorAll('li');
const manualView = document.getElementById('manualView');
const forumView = document.getElementById('forumView');
const forumDetailView = document.getElementById('forumDetailView');
const btnManual = document.getElementById('btnManual');
const btnForum = document.getElementById('btnForum');
const btnDownload = document.getElementById('btnDownload');
const pageTitle = document.getElementById('pageTitle');
const searchInput = document.getElementById('searchInput');
const logoHome = document.getElementById('logoHome');

if (logoHome) {
    logoHome.addEventListener('click', () => {
        window.location.href = '/';
    });
}

// [New] Model Config & Active Model Sync
async function fetchHubConfig() {
    try {
        const res = await fetch('/api/config');
        if (res.ok) {
            hubConfig = await res.json();
            syncPlaygroundParams();
        }
    } catch (e) {
        console.warn('Failed to fetch hub config:', e);
    }
}

async function fetchActiveModel() {
    try {
        const res = await fetch('/api/models');
        if (res.ok) {
            const data = await res.json();
            if (data.data && data.data.length > 0) {
                activeModelId = data.data[0].id;
                syncPlaygroundParams();
            }
        }
    } catch (e) {
        console.warn('Failed to fetch active model:', e);
    }
}

async function syncPlaygroundParams() {
    const modelEl = document.getElementById('activeModel');
    const tempEl = document.getElementById('activeTemp');
    const effortEl = document.getElementById('activeEffort');
    
    // Model ID
    if (modelEl) modelEl.textContent = activeModelId || 'Loading...';
    
    // Temperature logic
    let displayTemp = '0.7'; // logical default
    if (hubConfig && hubConfig.model_adapters) {
        const targetModel = activeModelId || hubConfig.default_model;
        if (targetModel) {
            const modelKey = Object.keys(hubConfig.model_adapters).find(k => 
                targetModel.toLowerCase().includes(k.toLowerCase())
            );
            if (modelKey && hubConfig.model_adapters[modelKey].temperature !== undefined) {
                displayTemp = hubConfig.model_adapters[modelKey].temperature.toFixed(1);
            }
        }
    }
    if (tempEl) tempEl.textContent = displayTemp;

    // Effort (synced from currentPrompt if open)
    // [Standardization] Always show True/False for Reasoning based on enableThinking
    if (effortEl && currentPrompt) {
        effortEl.textContent = (currentPrompt.enableThinking === true) ? 'True' : 'False';
    }
}

// Initialize
async function init() {
    try {
        // Parallelize initial metadata/content loading
        const [deptRes, promptRes, manualRes, configRes, activeModelRes] = await Promise.all([
            fetch('/api/departments'),
            fetch('/api/prompts'),
            fetch('/api/manual'),
            fetchHubConfig(),
            fetchActiveModel()
        ]);

        // Process Departments
        if (deptRes.ok) {
            try {
                const deptData = await deptRes.json();
                deptData.forEach(d => {
                    deptMap[d.id] = d.label;
                    deptClassMap[d.id] = d.css_class;
                    deptIconMap[d.id] = d.icon;
                });
            } catch (e) {
                console.warn('Failed to parse department metadata:', e);
            }
        }

        // Process Manual Content
        if (manualRes.ok) {
            try {
                manualData = await manualRes.json();
            } catch (e) {
                console.warn('Failed to parse manual content:', e);
            }
        }

        // Process Prompts
        const rawData = await promptRes.json();

        // Map backend snake_case to frontend camelCase
        promptsData = rawData.map(item => ({
            id: item.prompt_id,
            title: item.title,
            creator: item.creator_id,
            departmentId: item.department || '일반',
            department: deptMap[item.department] || item.department || '일반',
            dateCreated: item.created_at ? item.created_at.split(' ')[0] : '',
            dateUpdated: item.updated_at ? item.updated_at.split(' ')[0] : '',
            totalRuns: item.usage_count || 0, 
            globalRuns: item.usage_count || 0,
            likeCount: item.like_count || 0,
            userLiked: item.user_liked === 1,
            description: item.description || '',
            summary: item.summary || item.description || '',
            promptContent: item.prompt_content || '',
            args: item.arguments ? item.arguments.join(', ') : 'None',
            exampleInput: item.example_input || '',
            ragContent: item.rag_content || '',
            testInput: '', // Per-prompt input persistence
            lastTestResult: '',
            // [New] Extended fields
            reasoningEffort: item.reasoning_effort || 'medium',
            enableThinking: item.enable_thinking,
            operationMethod: item.operation_method || 'Replace',
            postActionDelaySeconds: item.post_action_delay_seconds || 0,
            postActionHotkey: item.post_action_hotkey || 0,
            postActionHotkeyModifiers: item.post_action_hotkey_modifiers || 0,
            followingActionPresets: item.following_action_presets || [],
            useAiFollowingAction: item.use_ai_following_action === true || item.use_ai_following_action === 1,
            selectedFollowingActionPresetId: item.selected_following_action_preset_id || null,
            tools: item.tools || [],
            lastRunPromptContent: item.last_run_prompt_content || null,
            lastRunSystemPrompt: item.last_run_system_prompt || null,
            lastRunAt: item.last_run_at || null,
            sharedModelName: item.shared_model_name || 'Unknown',
            sharedTemperature: item.shared_temperature,
            sharedUseModelDefaultTemperature: item.shared_use_model_default_temperature !== 0
        }));

        renderPrompts(promptsData);
        setupFilters();
        setupSearch();
        setupModal();
        setupDownload();
        setupManual();
        initManualView();
        setupForum();
        await restoreStateFromUrl();
        
        // [New] URL Hash를 통한 자동 모달 띄우기 (WinForms 연동)
        checkUrlHash();
    } catch (error) {
        console.error('Error loading prompts:', error);
        grid.innerHTML = `<p class="error">Failed to load prompts. Please try again later.</p>`;
    }
}

// [New] URL Hash 파싱 및 자동 모달 제어
function checkUrlHash() {
    const hash = window.location.hash;
    if (!hash || !hash.includes('forum-write')) return;

    const queryStr = hash.split('?')[1];
    if (queryStr) {
        const params = new URLSearchParams(queryStr);
        const creator = params.get('creator');
        const id = params.get('id');

        if (creator && id) {
            // 데이터 렌더링 완료를 위해 약간의 지연 후 실행
            setTimeout(() => {
                const item = promptsData.find(p => p.id === id && p.creator === creator);
                if (item) {
                    openForumWriteModal(item);
                }
            }, 500);
        }
    }
}

// Render Function
function renderPrompts(data) {
    grid.innerHTML = '';
    if (data.length === 0) {
        grid.innerHTML = `<p class="text-secondary">No prompts found.</p>`;
        return;
    }
    data.forEach(item => {
        const deptClass = deptClassMap[item.departmentId] || 'general';
        const deptIcon = deptIconMap[item.departmentId] || 'fa-tag';
        const card = safeRendering.createPromptCard(document, item, {
            departmentClass: deptClass,
            departmentIcon: deptIcon,
            onOpen: viewPromptDetail,
            onLike: toggleLikeFromCard
        });
        grid.appendChild(card);
    });
}

// Like toggle from card
async function toggleLikeFromCard(el, creatorId, promptId) {
    try {
        const response = await fetch('/api/prompts/like', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ creator_id: creatorId, prompt_id: promptId })
        });
        const data = await response.json();

        // Update card UI
        const icon = el.querySelector('i');
        const countEl = el.querySelector('.like-count');
        countEl.textContent = data.like_count;

        if (data.action === 'liked') {
            icon.className = 'fa-solid fa-heart';
            el.classList.add('liked');
        } else {
            icon.className = 'fa-regular fa-heart';
            el.classList.remove('liked');
        }

        // Update data model
        const item = promptsData.find(p => p.id === promptId && p.creator === creatorId);
        if (item) {
            item.likeCount = data.like_count;
            item.userLiked = data.action === 'liked';
        }

        // Update modal if open
        if (currentPrompt && currentPrompt.id === promptId && currentPrompt.creator === creatorId) {
            document.getElementById('modalLikeCount').textContent = data.like_count;
        }
    } catch (err) {
        console.error('Like toggle failed:', err);
    }
}

// Like toggle from modal
async function toggleLikeFromModal() {
    if (!currentPrompt) return;
    try {
        const response = await fetch('/api/prompts/like', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ creator_id: currentPrompt.creator, prompt_id: currentPrompt.id })
        });
        const data = await response.json();

        currentPrompt.likeCount = data.like_count;
        currentPrompt.userLiked = data.action === 'liked';

        document.getElementById('modalLikeCount').textContent = data.like_count;

        // Re-render cards to sync
        applyFilters();
    } catch (err) {
        console.error('Like toggle failed:', err);
    }
}

/* function updateModalLikeButton(liked) {
    const btn = document.getElementById('btnModalLike');
    if (!btn) return;
    if (liked) {
        btn.innerHTML = '<i class="fa-solid fa-heart"></i> 좋아요 취소';
        btn.classList.add('liked');
    } else {
        btn.innerHTML = '<i class="fa-solid fa-heart"></i> 좋아요';
        btn.classList.remove('liked');
    }
} */

function updateModalLikeButton(liked) {
    const btn = document.getElementById('btnModalLike');
    if (!btn) return;
    btn.innerHTML = liked
        ? '<i class="fa-solid fa-heart"></i> Unlike'
        : '<i class="fa-solid fa-heart"></i> Like';
    btn.classList.toggle('liked', liked);
}

function setElementText(el, text) {
    if (!el) return;

    if ('value' in el) {
        el.value = text;
        return;
    }

    el.innerText = text;
}

// Search
function setupSearch() {
    searchInput.addEventListener('input', (e) => {
        showGrid();
        applyFilters();
    });
}

// Filters & Sorting
function setupFilters() {
    deptFilters.forEach(li => {
        li.addEventListener('click', () => {
            showGrid();
            deptFilters.forEach(el => el.classList.remove('active'));
            li.classList.add('active');
            applyFilters();
        });
    });

    sortFilters.forEach(li => {
        li.addEventListener('click', () => {
            showGrid();
            sortFilters.forEach(el => el.classList.remove('active'));
            li.classList.add('active');
            applyFilters();
        });
    });
}

function applyFilters() {
    const query = searchInput.value;
    const activeDept = document.getElementById('deptFilter').querySelector('.active')?.getAttribute('data-filter') || 'all';
    const activeSort = document.getElementById('sortFilter').querySelector('.active')?.getAttribute('data-sort') || 'newest';
    const filtered = promptFiltering.selectPrompts(promptsData, query, activeDept, activeSort);

    renderPrompts(filtered);
    updateSidebarVisibility();
    syncStateToUrl();
}

function updateSidebarVisibility() {
    const sidebarSecondary = document.getElementById('sidebarSecondary');
    const currentView = getCurrentView();

    if (sidebarSecondary) {
        if (currentView === 'prompts') {
            sidebarSecondary.classList.remove('hidden');
        } else {
            sidebarSecondary.classList.add('hidden');
        }
    }
}

// View Switching
function showGrid() {
    grid.classList.remove('hidden');
    manualView.classList.add('hidden');
    forumView.classList.add('hidden');
    forumDetailView.classList.add('hidden');
    btnManual.classList.remove('active');
    btnForum.classList.remove('active');
    updateSidebarVisibility();
    syncStateToUrl('push');
}

async function showManual() {
    grid.classList.add('hidden');
    forumView.classList.add('hidden');
    forumDetailView.classList.add('hidden');
    manualView.classList.remove('hidden');
    pageTitle.style.display = "none";

    btnManual.classList.add('active');
    btnForum.classList.remove('active');
    deptFilters.forEach(el => el.classList.remove('active'));
    sortFilters.forEach(el => el.classList.remove('active'));
    updateSidebarVisibility();
    syncStateToUrl('push');
    
    // [Fixed] Always render documentation when manual view is shown
    if (typeof loadAndRenderManual === 'function') {
        loadAndRenderManual(currentManualDoc);
    }
}

function showForum(options = {}) {
    grid.classList.add('hidden');
    manualView.classList.add('hidden');
    forumDetailView.classList.add('hidden');
    forumView.classList.remove('hidden');
    pageTitle.style.display = "none";

    deptFilters.forEach(el => el.classList.remove('active'));
    sortFilters.forEach(el => el.classList.remove('active'));
    btnManual.classList.remove('active');
    btnForum.classList.add('active');

    if (!options.skipLoad) {
        loadForumPosts(options.page || forumPage || 1, { skipHistory: options.skipHistory });
    }
    updateSidebarVisibility();
    if (!options.skipHistory) syncStateToUrl('push');
}

function goToForumWithFilter(promptTitle, promptCreator) {
    setForumFilters({
        ...getForumFilters(),
        promptTitle,
        promptCreator
    });
    showForum({ page: 1 });
}

function setupDownload() {
    if (btnDownload) {
        btnDownload.addEventListener('click', () => {
            window.location.href = '/updates/lmreplacer/lmreplacer.zip';
        });
    }
}

function setupManual() {
    btnManual.addEventListener('click', showManual);
}

// ==================== Forum ====================

function setupForum() {
    if (btnForum) btnForum.addEventListener('click', showForum);
    
    const bindEl = (id, event, fn) => {
        const el = document.getElementById(id);
        if (el) el.addEventListener(event, fn);
    };

    bindEl('btnNewPost', 'click', openForumWriteModal);
    bindEl('closeForumWrite', 'click', closeForumWriteModal);
    bindEl('btnCancelPost', 'click', closeForumWriteModal);
    bindEl('btnSubmitPost', 'click', submitForumPost);
    bindEl('btnSubmitComment', 'click', submitForumComment);
    
    const writeModal = document.getElementById('forumWriteModal');
    if (writeModal) {
        writeModal.addEventListener('click', (e) => {
            if (e.target === writeModal) closeForumWriteModal();
        });
    }

    bindEl('forumImages', 'change', previewImages);
    bindEl('btnForumSearch', 'click', () => loadForumPosts(1));
    
    ['filterForumTitle', 'filterForumAuthor', 'filterForumPromptTitle'].forEach(id => {
        bindEl(id, 'keypress', (e) => {
            if (e.key === 'Enter') loadForumPosts(1);
        });
    });

    bindEl('btnWriteForumFromPrompt', 'click', () => {
        if (!currentPrompt) return;
        const p = currentPrompt;
        closeModal();
        openForumWriteModal(p);
    });

    window.addEventListener('popstate', restoreStateFromUrl);
}

async function loadForumPosts(page = 1, options = {}) {
    forumPage = page;
    const filters = getForumFilters();
    const titleFilter = filters.title;
    const authorFilter = filters.author;
    const promptTitleFilter = filters.promptTitle;
    const promptDeptFilter = filters.promptDepartment;

    let url = `/api/forum?page=${page}&limit=15`;
    if (titleFilter) url += `&title=${encodeURIComponent(titleFilter)}`;
    if (authorFilter) url += `&author=${encodeURIComponent(authorFilter)}`;
    if (promptTitleFilter) url += `&prompt_title=${encodeURIComponent(promptTitleFilter)}`;
    if (promptDeptFilter) url += `&prompt_department=${encodeURIComponent(promptDeptFilter)}`;

    try {
        const response = await fetch(url);
        const data = await response.json();

        const list = document.getElementById('forumList');
        list.innerHTML = '';

        if (data.posts.length === 0) {
            list.innerHTML = `
                <div class="empty-state-container">
                    <i class="fa-solid fa-comments-slash empty-state-icon"></i>
                    <h3>검색 결과가 없습니다</h3>
                    <p>프롬프트 팁이나 의견을 남겨 포럼의 첫 주인공이 되어보세요!</p>
                </div>
            `;
        } else {
            data.posts.forEach(post => {
                const el = safeRendering.createForumPostCard(document, post, {
                    formatDate,
                    onOpen: openForumDetail
                });
                list.appendChild(el);
            });
        }

        // Pagination
        renderForumPagination(data.page, data.total_pages);
        if (!options.skipHistory) {
            syncStateToUrl();
        }
    } catch (err) {
        console.error('Failed to load forum posts:', err);
    }
}

function renderForumPagination(current, total) {
    const container = document.getElementById('forumPagination');
    container.innerHTML = '';
    if (total <= 1) return;

    for (let i = 1; i <= total; i++) {
        const btn = document.createElement('button');
        btn.textContent = i;
        btn.className = i === current ? 'page-btn active' : 'page-btn';
        btn.addEventListener('click', () => loadForumPosts(i));
        container.appendChild(btn);
    }
}

async function openForumDetail(postId, options = {}) {
    try {
        const response = await fetch(`/api/forum/${postId}`);
        const post = await response.json();

        forumView.classList.add('hidden');
        forumDetailView.classList.remove('hidden');
        if (options.pushHistory !== false) {
            syncStateToUrl('push');
        }

        const detail = document.getElementById('forumPostDetail');
        const linkedPromptDetail = document.getElementById('forumLinkedPromptDetail');
        safeRendering.renderForumPostDetail(document, detail, post, {
            formatDate,
            onEdit: editForumPost,
            onDelete: deleteForumPost,
            onOpenImage: url => window.open(url, '_blank')
        });
        updateSidebarVisibility();

        if (linkedPromptDetail) {
            const linkedPrompt = post.linked_prompt;
            safeRendering.renderLinkedPrompt(document, linkedPromptDetail, linkedPrompt, {
                departmentClass: linkedPrompt
                    ? deptClassMap[linkedPrompt.department] || 'general'
                    : 'general',
                departmentIcon: linkedPrompt
                    ? deptIconMap[linkedPrompt.department] || 'fa-tag'
                    : 'fa-tag',
                onOpen: openModalById
            });
        }

        // Render comments
        currentForumPostId = postId;
        renderForumComments(post.comments || [], post.author_ip);
    } catch (err) {
        console.error('Failed to load forum post:', err);
    }
}

function renderForumComments(comments, postAuthorIp) {
    const list = document.getElementById('commentsList');
    const count = document.getElementById('commentCount');

    count.textContent = comments.length;
    safeRendering.renderForumComments(document, list, comments, {
        postId: currentForumPostId,
        postAuthorIp,
        formatDate,
        onEdit: editForumComment,
        onDelete: deleteForumComment
    });
}

function openForumWriteModal(preselectedPrompt = null) {
    const modal = document.getElementById('forumWriteModal');
    modal.classList.remove('hidden');
    lockBodyScroll();

    // Reset form
    document.getElementById('forumAuthor').value = '';
    document.getElementById('forumPassword').value = '';
    document.getElementById('forumTitle').value = '';
    document.getElementById('forumContent').value = '';
    document.getElementById('forumImages').value = '';
    document.getElementById('imagePreview').innerHTML = '';

    // Populate prompt select
    const select = document.getElementById('forumPromptSelect');
    select.innerHTML = '<option value="">— 없음 (범용 글) —</option>';
    promptsData.forEach(p => {
        const opt = document.createElement('option');
        opt.value = `${p.creator}|${p.id}`;
        opt.textContent = `${p.title} (by ${p.creator})`;
        select.appendChild(opt);
    });

    // Preselect if from prompt modal
    if (preselectedPrompt && preselectedPrompt.creator && preselectedPrompt.id) {
        select.value = `${preselectedPrompt.creator}|${preselectedPrompt.id}`;
    }

    const content = modal.querySelector('.forum-write-content');
    if (content) content.scrollTop = 0;
}

function closeForumWriteModal() {
    document.getElementById('forumWriteModal').classList.add('hidden');
    unlockBodyScroll();
}

function previewImages() {
    const files = document.getElementById('forumImages').files;
    const preview = document.getElementById('imagePreview');
    preview.innerHTML = '';
    
    for (let i = 0; i < files.length; i++) {
        const reader = new FileReader();
        reader.onload = (e) => {
            const img = document.createElement('img');
            img.src = e.target.result;
            img.className = 'preview-img';
            preview.appendChild(img);
        };
        reader.readAsDataURL(files[i]);
    }
}

async function submitForumPost() {
    const title = document.getElementById('forumTitle').value.trim();
    const content = document.getElementById('forumContent').value.trim();
    const password = document.getElementById('forumPassword').value.trim();
    const author = document.getElementById('forumAuthor').value.trim() || '익명';

    if (!title) { alert('제목을 입력하세요.'); return; }
    if (!content) { alert('내용을 입력하세요.'); return; }
    if (!password) { alert('비밀번호를 입력하세요 (삭제 시 필요).'); return; }

    // Parse prompt selection
    let promptCreatorId = null;
    let promptPromptId = null;
    const promptVal = document.getElementById('forumPromptSelect').value;
    if (promptVal) {
        const parts = promptVal.split('|');
        promptCreatorId = parts[0];
        promptPromptId = parts[1];
    }

    try {
        const response = await fetch('/api/forum', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({
                title: title,
                content: content,
                author_name: author,
                password: password,
                prompt_creator_id: promptCreatorId,
                prompt_prompt_id: promptPromptId
            })
        });
        const data = await response.json();

        if (data.status === 'success') {
            // Upload images if any
            const files = document.getElementById('forumImages').files;
            for (let i = 0; i < files.length; i++) {
                const formData = new FormData();
                formData.append('file', files[i]);
                await fetch(`/api/forum/${data.post_id}/images`, {
                    method: 'POST',
                    body: formData
                });
            }

            closeForumWriteModal();
            showForum();
        } else {
            alert('게시 실패: ' + (data.detail || '알 수 없는 에러'));
        }
    } catch (err) {
        alert('네트워크 에러: ' + err.message);
    }
}

async function deleteForumPost(postId) {
    const password = prompt('삭제하려면 비밀번호를 입력하세요:');
    if (!password) return;

    try {
        const response = await fetch(`/api/forum/${postId}`, {
            method: 'DELETE',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ password: password })
        });

        if (response.ok) {
            alert('삭제되었습니다.');
            showForum();
        } else {
            const data = await response.json();
            alert(data.detail || '삭제 실패');
        }
    } catch (err) {
        alert('네트워크 에러: ' + err.message);
    }
}

async function submitForumComment() {
    if (!currentForumPostId) return;
    
    const content = document.getElementById('commentContent').value.trim();
    const author = document.getElementById('commentAuthor').value.trim() || '익명';
    const password = document.getElementById('commentPassword').value.trim();
    
    if (!content) { alert('댓글 내용을 입력하세요.'); return; }
    if (!password) { alert('비밀번호를 입력하세요 (삭제 시 필요).'); return; }
    
    try {
        const response = await fetch(`/api/forum/${currentForumPostId}/comments`, {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({
                content: content,
                author_name: author,
                password: password
            })
        });
        
        const data = await response.json();
        if (data.status === 'success') {
            document.getElementById('commentContent').value = '';
            document.getElementById('commentAuthor').value = '';
            document.getElementById('commentPassword').value = '';
            openForumDetail(currentForumPostId); // Reload post to show new comment
        } else {
            alert('댓글 작성 실패: ' + (data.detail || '알 수 없는 에러'));
        }
    } catch (err) {
        alert('네트워크 에러: ' + err.message);
    }
}

async function deleteForumComment(postId, commentId) {
    const password = prompt('댓글을 삭제하려면 비밀번호를 입력하세요:');
    if (!password) return;
    
    try {
        const response = await fetch(`/api/forum/${postId}/comments/${commentId}`, {
            method: 'DELETE',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ password: password })
        });
        
        if (response.ok) {
            openForumDetail(postId); // Reload post
        } else {
            const data = await response.json();
            alert(data.detail || '삭제 실패');
        }
    } catch (err) {
        alert('네트워크 에러: ' + err.message);
    }
}

async function editForumPost(postId, currentTitle, currentContent) {
    const nextTitle = prompt('수정할 글 제목을 입력하세요:', currentTitle || '');
    if (nextTitle === null) return;

    const trimmedTitle = nextTitle.trim();
    if (!trimmedTitle) {
        alert('제목을 입력하세요.');
        return;
    }

    const nextContent = prompt('수정할 글 내용을 입력하세요:', currentContent || '');
    if (nextContent === null) return;

    const trimmedContent = nextContent.trim();
    if (!trimmedContent) {
        alert('내용을 입력하세요.');
        return;
    }

    const password = prompt('글을 수정하려면 비밀번호를 입력하세요:');
    if (!password) return;

    try {
        const response = await fetch(`/api/forum/${postId}`, {
            method: 'PUT',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({
                title: trimmedTitle,
                content: trimmedContent,
                password
            })
        });

        if (response.ok) {
            openForumDetail(postId, { pushHistory: false });
        } else {
            const data = await response.json();
            alert(data.detail || '수정 실패');
        }
    } catch (err) {
        alert('네트워크 에러: ' + err.message);
    }
}

async function editForumComment(postId, commentId, currentContent) {
    const nextContent = prompt('수정할 댓글 내용을 입력하세요:', currentContent || '');
    if (nextContent === null) return;

    const trimmed = nextContent.trim();
    if (!trimmed) {
        alert('댓글 내용을 입력하세요.');
        return;
    }

    const password = prompt('댓글을 수정하려면 비밀번호를 입력하세요:');
    if (!password) return;

    try {
        const response = await fetch(`/api/forum/${postId}/comments/${commentId}`, {
            method: 'PUT',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ password, content: trimmed })
        });

        if (response.ok) {
            openForumDetail(postId, { pushHistory: false });
        } else {
            const data = await response.json();
            alert(data.detail || '수정 실패');
        }
    } catch (err) {
        alert('네트워크 에러: ' + err.message);
    }
}

// Helper
function formatDate(dateStr) {
    if (!dateStr) return '';
    const d = new Date(dateStr);
    const year = d.getFullYear();
    const month = String(d.getMonth() + 1).padStart(2, '0');
    const day = String(d.getDate()).padStart(2, '0');
    const hour = String(d.getHours()).padStart(2, '0');
    const min = String(d.getMinutes()).padStart(2, '0');
    return `${year}-${month}-${day} ${hour}:${min}`;
}

function openModalById(creatorId, promptId) {
    const item = promptsData.find(p => p.id === promptId && p.creator === creatorId);
    if (item) {
        viewPromptDetail(item);
    } else {
        alert('프롬프트를 찾을 수 없습니다.');
    }
}

// Tool Detail Helpers
function normalizeTool(tool, index) {
    const fallback = { 
        name: `Tool ${index + 1}`, 
        description: '', 
        parameters_json: '', 
        script_body: '' 
    };

    if (!tool) return fallback;

    if (typeof tool === 'string') {
        return { ...fallback, name: tool };
    }
    
    if (typeof tool !== 'object') return fallback;

    // OpenAI style
    if (tool.function) {
        return {
            name: tool.function.name || fallback.name,
            description: tool.function.description || '',
            parameters_json: tool.function.parameters ? JSON.stringify(tool.function.parameters, null, 2) : '',
            script_body: tool.script_body || ''
        };
    }

    // Raw tool object
    return {
        name: tool.name || fallback.name,
        description: tool.description || '',
        parameters_json: tool.parameters_json || (tool.parameters ? JSON.stringify(tool.parameters, null, 2) : ''),
        script_body: tool.script_body || ''
    };
}

function formatToolParameters(params) {
    if (!params) return 'None';
    if (typeof params === 'object') return JSON.stringify(params, null, 2);
    try {
        const parsed = JSON.parse(params);
        return JSON.stringify(parsed, null, 2);
    } catch (e) {
        return params;
    }
}

function renderToolChips(tools) {
    const container = document.getElementById('modalToolsList');
    if (!container) return;
    
    container.innerHTML = '';
    const panel = document.getElementById('toolDetailPanel');
    if (panel) panel.classList.add('hidden');

    if (!tools || tools.length === 0) {
        container.textContent = 'None';
        return;
    }

    tools.forEach((toolRaw, index) => {
        const tool = normalizeTool(toolRaw, index);
        const chip = document.createElement('div');
        chip.className = 'tool-chip';
        chip.textContent = tool.name || `Tool ${index + 1}`;
        chip.addEventListener('click', () => toggleToolDetail(tool, chip));
        container.appendChild(chip);
    });
}

function toggleToolDetail(tool, chip) {
    const panel = document.getElementById('toolDetailPanel');
    if (!panel) return;

    const isActive = chip.classList.contains('active');
    
    // Deactivate all chips
    document.querySelectorAll('.tool-chip').forEach(c => c.classList.remove('active'));

    if (isActive) {
        panel.classList.add('hidden');
    } else {
        chip.classList.add('active');
        panel.classList.remove('hidden');

        document.getElementById('toolDetailName').textContent = tool.name;
        document.getElementById('toolDetailDesc').textContent = tool.description || 'No description provided.';
        document.getElementById('toolDetailParams').textContent = formatToolParameters(tool.parameters_json);
        document.getElementById('toolDetailScript').textContent = tool.script_body || 'None';
    }
}

// Modal Logic
async function viewPromptDetail(item) {
    currentPrompt = item;
    console.log("Opening detail for:", item.title);

    // Refresh Playground (Effort only)
    const effortEl = document.getElementById('activeEffort');
    if (effortEl) effortEl.textContent = item.reasoningEffort || 'medium';

    const deptClass = deptClassMap[item.departmentId] || 'general';
    const deptIcon = deptIconMap[item.departmentId] || 'fa-tag';

    const titleEl = document.getElementById('modalTitle');
    if (titleEl) titleEl.innerText = item.title;
    
    const deptEl = document.getElementById('modalDept');
    if (deptEl) {
        safeRendering.renderDepartmentBadge(
            document,
            deptEl,
            item.department,
            deptClass,
            deptIcon
        );
    }

    const creatorEl = document.getElementById('modalCreator');
    if (creatorEl) creatorEl.innerText = item.creator;

    const createdEl = document.getElementById('modalDateCreated');
    if (createdEl) createdEl.innerText = item.dateCreated;

    const updatedEl = document.getElementById('modalDateUpdated');
    if (updatedEl) updatedEl.innerText = item.dateUpdated;

    const runsEl = document.getElementById('modalTotalRuns');
    if (runsEl) runsEl.innerText = item.totalRuns;

    const likeEl = document.getElementById('modalLikeCount');
    if (likeEl) likeEl.innerText = item.likeCount;

    // Configuration Snapshot
    const sharedModelEl = document.getElementById('modalSharedModel');
    if (sharedModelEl) sharedModelEl.innerText = item.sharedModelName || 'Unknown';

    const sharedTempEl = document.getElementById('modalSharedTemp');
    if (sharedTempEl) {
        if (item.sharedUseModelDefaultTemperature) {
            sharedTempEl.innerText = 'Model Default';
        } else if (typeof item.sharedTemperature === 'number') {
            sharedTempEl.innerText = item.sharedTemperature.toFixed(1);
        } else {
            sharedTempEl.innerText = 'Default';
        }
    }

    const descEl = document.getElementById('modalDesc');
    if (descEl) descEl.innerText = item.description;

    const reasoningEl = document.getElementById('modalReasoningEffort');
    if (reasoningEl) {
        // [Standardization] Always show True/False for Reasoning
        reasoningEl.innerText = (item.enableThinking === true) ? 'True' : 'False';
    }
    
    const promptContentEl = document.getElementById('tab-shared');
    if (promptContentEl) {
        safeRendering.renderPromptContent(
            document,
            promptContentEl,
            item.promptContent,
            item.ragContent
        );
    }

    const lastRunEl = document.getElementById('tab-last_run');
    if (lastRunEl) lastRunEl.innerText = item.lastRunPromptContent || "저장된 데이터 없음";

    const argsEl = document.getElementById('modalArgs');
    if (argsEl) argsEl.innerText = (item.args && item.args.trim() && item.args !== 'None') ? item.args : 'None';

    const tabLastRun = document.getElementById('tabLastRun');
    if (tabLastRun) {
        if (item.lastRunPromptContent) {
            tabLastRun.disabled = false;
            tabLastRun.classList.remove('hidden');
        } else {
            tabLastRun.disabled = true;
            tabLastRun.classList.add('hidden');
        }
    }

    const toolList = document.getElementById('modalToolsList');
    if (toolList) {
        renderToolChips(item.tools);
    }
    
    // Restore runtime settings sync
    syncPlaygroundParams();

    const exampleInputEl = document.getElementById('modalExampleInput');
    if (exampleInputEl) exampleInputEl.innerText = item.exampleInput || "None";
    
    const testInputEl = document.getElementById('testInput');
    if (testInputEl) testInputEl.value = item.testInput || item.exampleInput || '';

    const testResultEl = document.getElementById('testResult');
    setElementText(testResultEl, item.lastTestResult || 'Click "Run Test" to see output...');

    if (modal) {
        modal.classList.remove('hidden');
        lockBodyScroll();

        const modalInfo = modal.querySelector('.modal-info');
        const modalPlayground = modal.querySelector('.modal-playground');
        if (modalInfo) modalInfo.scrollTop = 0;
        if (modalPlayground) modalPlayground.scrollTop = 0;
    }

    const defaultTab = document.querySelector('.tab-btn[data-tab="shared"]');
    if (defaultTab) defaultTab.click();
}



function closeModal() {
    modal.classList.add('hidden');
    unlockBodyScroll();
    currentPrompt = null;
}

function setupModal() {
    if (closeModalBtn) closeModalBtn.addEventListener('click', closeModal);
    window.addEventListener('click', (e) => {
        if (e.target === modal) closeModal();
    });

    // ESC key listener to close modals
    window.addEventListener('keydown', (e) => {
        if (e.key === 'Escape') {
            if (!modal.classList.contains('hidden')) closeModal();
            const forumWrite = document.getElementById('forumWriteModal');
            if (forumWrite && !forumWrite.classList.contains('hidden')) closeForumWriteModal();
        }
    });

    document.querySelectorAll('.tab-btn').forEach(btn => {
        btn.addEventListener('click', () => {
            document.querySelectorAll('.tab-btn').forEach(b => b.classList.remove('active'));
            document.querySelectorAll('.tab-content').forEach(c => {
                c.classList.remove('active');
                c.classList.add('hidden');
            });
            
            btn.classList.add('active');
            const tabId = btn.getAttribute('data-tab');
            const target = document.getElementById('tab-' + tabId);
            if (target) {
                target.classList.add('active');
                target.classList.remove('hidden');
            }
        });
    });

    const btnTest = document.getElementById('btnRunTest');
    if (btnTest) btnTest.addEventListener('click', executeTest);

    const btnClearTest = document.getElementById('btnClearTest');
    if (btnClearTest) {
        btnClearTest.addEventListener('click', () => {
            const inputEl = document.getElementById('testInput');
            const resultEl = document.getElementById('testResult');
            if (inputEl) inputEl.value = '';
            setElementText(resultEl, '');
        });
    }

    const btnImp = document.getElementById('btnImport');
    if (btnImp) btnImp.addEventListener('click', () => {
        if (!currentPrompt) return;

        if (confirm("LM Replacer가 실행 중이라면 해당 프롬프트가 자동으로 추가/갱신됩니다. 계속하시겠습니까?")) {
            let toolsBase64 = "";
            try {
                if (currentPrompt.tools && currentPrompt.tools.length > 0) {
                    const toolsJson = JSON.stringify(currentPrompt.tools);
                    toolsBase64 = btoa(unescape(encodeURIComponent(toolsJson)));
                }
            } catch (e) {
                console.error("Failed to encode tools for import:", e);
            }

            const protocolUrl = safeRendering.buildImportProtocolUrl(
                currentPrompt,
                toolsBase64
            );
            window.location.href = protocolUrl;
            alert("LM Replacer로 요청을 보냈습니다. 앱에서 확인해주세요.");
        }
    });

    const btnReadF = document.getElementById('btnReadForumFromPrompt');
    if (btnReadF) btnReadF.addEventListener('click', () => {
        if (!currentPrompt) return;
        const title = currentPrompt.title;
        const creator = currentPrompt.creator;
        closeModal();
        goToForumWithFilter(title, creator);
    });
}

// Start
init();
// --- Documentation Rendering (Manual) ---

let currentManualDoc = 'PromptGuide.md';

function initManualView() {
    const tabs = document.querySelectorAll('.manual-tab');
    if (manualData || !manualView.classList.contains('hidden')) {
        loadAndRenderManual(currentManualDoc);
    }
}

async function loadAndRenderManual(docName) {
    const container = document.getElementById('manualContent');
    if (!container) return;

    currentManualDoc = docName;

    // Use pre-loaded data if available, otherwise fetch
    let markdown = (manualData && manualData[docName]) ? manualData[docName] : null;

    if (!markdown) {
        container.innerHTML = '<div class="loading-doc">문서를 불러오는 중...</div>';
        try {
            const response = await fetch(`/api/docs/${docName}`);
            if (!response.ok) throw new Error('Failed to fetch document');
            markdown = await response.text();
        } catch (err) {
            console.error('Manual load failed:', err);
            container.innerHTML = '<div class="error-doc">문서를 불러오지 못했습니다. 파일이 존재하지 않거나 서버 오류가 발생했습니다.</div>';
            return;
        }
    }

    // Render markdown
    if (window.marked) {
        container.innerHTML = marked.parse(markdown);
        container.scrollTop = 0;
    } else {
        container.innerHTML = '<div class="error-doc">렌더러를 로드하지 못했습니다.</div>';
    }
}

// Ensure manual loads when view changes
const originalSwitchView = window.switchView; // If such a function exists
// Actually I'll just check manualView visibility in initManualView or similar
// In this project, the sidebar clicks call individual functions or toggle classes.
// I'll wrap the manual sidebar click if needed, or simply call load from init.

document.getElementById('navManual')?.addEventListener('click', () => {
    loadAndRenderManual(currentManualDoc);
});
