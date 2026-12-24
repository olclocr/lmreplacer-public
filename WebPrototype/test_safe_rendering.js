'use strict';

const assert = require('node:assert/strict');
const test = require('node:test');

const rendering = require('./safe_rendering.js');


class FakeClassList {
    constructor(element) {
        this.element = element;
    }

    values() {
        return this.element.className.split(/\s+/).filter(Boolean);
    }

    contains(name) {
        return this.values().includes(name);
    }

    add(...names) {
        const values = new Set(this.values());
        names.forEach(name => values.add(name));
        this.element.className = [...values].join(' ');
    }

    remove(...names) {
        const removed = new Set(names);
        this.element.className = this.values()
            .filter(name => !removed.has(name))
            .join(' ');
    }
}


class FakeNode {
    constructor(tagName = null, nodeText = '') {
        this.tagName = tagName;
        this.nodeText = nodeText;
        this.children = [];
        this.parentElement = null;
        this.className = '';
        this.classList = new FakeClassList(this);
        this.dataset = {};
        this.style = {};
        this.listeners = new Map();
        this.title = '';
        this.src = '';
        this.alt = '';
        this.type = '';
    }

    set innerHTML(_) {
        throw new Error('Production rendering must not assign innerHTML.');
    }

    get textContent() {
        if (this.tagName === null) {
            return this.nodeText;
        }
        return this.children.map(child => child.textContent).join('');
    }

    set textContent(value) {
        this.children = [new FakeNode(null, String(value))];
        this.children[0].parentElement = this;
    }

    appendChild(child) {
        child.parentElement = this;
        this.children.push(child);
        return child;
    }

    append(...children) {
        children.forEach(child => this.appendChild(child));
    }

    replaceChildren(...children) {
        this.children = [];
        this.append(...children);
    }

    addEventListener(type, listener) {
        const listeners = this.listeners.get(type) || [];
        listeners.push(listener);
        this.listeners.set(type, listeners);
    }

    click() {
        let stopped = false;
        const event = {
            stopPropagation() {
                stopped = true;
            },
        };
        (this.listeners.get('click') || []).forEach(listener => listener(event));
        if (!stopped && this.parentElement) {
            this.parentElement.click();
        }
    }
}


class FakeDocument {
    createElement(tagName) {
        return new FakeNode(tagName.toLowerCase());
    }

    createTextNode(value) {
        return new FakeNode(null, String(value));
    }
}


function findAll(root, predicate) {
    const matches = [];
    if (predicate(root)) {
        matches.push(root);
    }
    root.children.forEach(child => matches.push(...findAll(child, predicate)));
    return matches;
}


function findByClass(root, className) {
    return findAll(root, node => node.classList.contains(className));
}


function assertNoExecutableMarkup(root) {
    assert.equal(findAll(root, node => node.tagName === 'script').length, 0);
    assert.equal(findAll(root, node => node.tagName === 'iframe').length, 0);
    assert.equal(findAll(root, node => node.tagName === 'svg').length, 0);
    for (const node of findAll(root, () => true)) {
        assert.equal(
            [...node.listeners.keys()].some(name => name.startsWith('on')),
            false,
        );
    }
}


const maliciousTag = '<img src=x onerror="globalThis.xss=1">';
const quoteBreaker = `');globalThis.xss=2;//" autofocus onfocus="globalThis.xss=3`;


test('prompt cards render malicious metadata as text and preserve click behavior', () => {
    const document = new FakeDocument();
    const opened = [];
    const liked = [];
    const item = {
        id: quoteBreaker,
        title: maliciousTag,
        creator: quoteBreaker,
        department: `<svg onload="globalThis.xss=4">`,
        summary: `</div><script>globalThis.xss=5</script>`,
        likeCount: 7,
        globalRuns: 8,
        dateUpdated: maliciousTag,
        userLiked: true,
    };

    const card = rendering.createPromptCard(document, item, {
        departmentClass: 'general bad-token',
        departmentIcon: 'fa-tag" onclick="globalThis.xss=6',
        onOpen: value => opened.push(value),
        onLike: (element, creator, id) => liked.push({ element, creator, id }),
    });

    assert.match(card.textContent, /<img src=x onerror=/);
    assert.match(card.textContent, /<script>globalThis\.xss=5<\/script>/);
    assert.equal(findByClass(card, 'badge-general').length, 1);
    assertNoExecutableMarkup(card);

    const like = findByClass(card, 'like-btn')[0];
    like.click();
    assert.equal(opened.length, 0);
    assert.equal(liked[0].creator, quoteBreaker);
    assert.equal(liked[0].id, quoteBreaker);
    card.click();
    assert.deepEqual(opened, [item]);
});


test('forum list, detail, linked prompt, and comments keep data out of markup', () => {
    const document = new FakeDocument();
    const post = {
        id: 17,
        title: maliciousTag,
        content: `${maliciousTag}\n${quoteBreaker}`,
        author_name: quoteBreaker,
        created_at: maliciousTag,
        comment_count: 2,
        prompt_title: `<script>globalThis.xss=7</script>`,
        images: [{
            filename: `../x' onerror='globalThis.xss=8.png`,
            original_name: maliciousTag,
        }],
    };
    const openedPosts = [];
    const card = rendering.createForumPostCard(document, post, {
        formatDate: value => value,
        onOpen: id => openedPosts.push(id),
    });
    assertNoExecutableMarkup(card);
    assert.match(card.textContent, /<script>globalThis\.xss=7<\/script>/);
    card.click();
    assert.deepEqual(openedPosts, [17]);

    const detail = document.createElement('div');
    const events = [];
    rendering.renderForumPostDetail(document, detail, post, {
        formatDate: value => value,
        onEdit: (...args) => events.push(['edit', ...args]),
        onDelete: (...args) => events.push(['delete', ...args]),
        onOpenImage: (...args) => events.push(['image', ...args]),
    });
    assertNoExecutableMarkup(detail);
    assert.equal(findAll(detail, node => node.tagName === 'img').length, 1);
    const image = findByClass(detail, 'forum-image')[0];
    assert.equal(
        image.src,
        '/uploads/..%2Fx%27%20onerror%3D%27globalThis.xss%3D8.png',
    );
    assert.equal(image.alt, maliciousTag);
    image.click();
    assert.deepEqual(events[0], ['image', image.src]);

    const linked = document.createElement('div');
    linked.classList.add('hidden');
    rendering.renderLinkedPrompt(document, linked, {
        title: maliciousTag,
        creator_id: quoteBreaker,
        prompt_id: quoteBreaker,
        department: `<svg onload="globalThis.xss=9">`,
    }, {
        departmentClass: 'bad class',
        departmentIcon: 'bad icon',
        onOpen: (...args) => events.push(['open', ...args]),
    });
    assertNoExecutableMarkup(linked);
    assert.equal(linked.classList.contains('hidden'), false);
    findByClass(linked, 'btn-open-card')[0].click();
    assert.deepEqual(events.at(-1), ['open', quoteBreaker, quoteBreaker]);

    const comments = document.createElement('div');
    rendering.renderForumComments(document, comments, [{
        id: 33,
        author_name: maliciousTag,
        author_ip: '127.0.0.1',
        content: `${quoteBreaker}\n${maliciousTag}`,
        created_at: maliciousTag,
    }], {
        postId: 17,
        postAuthorIp: '127.0.0.1',
        formatDate: value => value,
        onEdit: (...args) => events.push(['comment-edit', ...args]),
        onDelete: (...args) => events.push(['comment-delete', ...args]),
    });
    assertNoExecutableMarkup(comments);
    findByClass(comments, 'comment-action-btn')[0].click();
    assert.deepEqual(events.at(-1), [
        'comment-edit',
        17,
        33,
        `${quoteBreaker}\n${maliciousTag}`,
    ]);
});


test('modal metadata and rag content remain text while rag toggles work', () => {
    const document = new FakeDocument();
    const department = document.createElement('span');
    rendering.renderDepartmentBadge(
        document,
        department,
        maliciousTag,
        'general onclick',
        'fa-tag" onmouseover="globalThis.xss=10',
    );
    assertNoExecutableMarkup(department);
    assert.equal(department.className, 'badge badge-general');
    assert.match(department.textContent, /<img src=x onerror=/);

    const content = document.createElement('div');
    rendering.renderPromptContent(
        document,
        content,
        `${maliciousTag} {RAG} ${quoteBreaker} { rag }`,
        `<script>globalThis.xss=11</script>`,
    );
    assertNoExecutableMarkup(content);
    assert.equal(findAll(content, node => node.tagName === 'img').length, 0);
    assert.equal(findByClass(content, 'rag-tag').length, 2);
    const tag = findByClass(content, 'rag-tag')[0];
    const rag = findByClass(content, 'rag-content')[0];
    assert.equal(rag.classList.contains('hidden'), true);
    tag.click();
    assert.equal(tag.classList.contains('hidden'), true);
    assert.equal(rag.classList.contains('hidden'), false);
    rag.click();
    assert.equal(tag.classList.contains('hidden'), false);
    assert.equal(rag.classList.contains('hidden'), true);
});


test('import protocol encodes every caller-controlled value', () => {
    const specialCreator = `creator with spaces/&?#%/+plus ${maliciousTag}`;
    const url = rendering.buildImportProtocolUrl({
        id: `id&creator=attacker#${quoteBreaker}`,
        creator: specialCreator,
    }, `+/=${quoteBreaker}`);

    assert.equal(url.startsWith('lmreplacer://import?'), true);
    assert.equal(url.includes(maliciousTag), false);
    const params = new URLSearchParams(url.split('?')[1]);
    assert.equal(params.get('id'), `id&creator=attacker#${quoteBreaker}`);
    assert.equal(params.get('creator'), specialCreator);
    assert.equal(params.get('tools'), `+/=${quoteBreaker}`);
});
