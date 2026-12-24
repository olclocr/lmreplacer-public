(function attachSafeRendering(root, factory) {
    const api = factory();

    if (typeof module === 'object' && module.exports) {
        module.exports = api;
    }

    root.LmrSafeRendering = api;
}(typeof globalThis !== 'undefined' ? globalThis : this, function createSafeRendering() {
    function text(value) {
        return value === null || value === undefined ? '' : String(value);
    }

    function safeClassToken(value, fallback) {
        const candidate = text(value);
        return /^[A-Za-z0-9_-]+$/.test(candidate) ? candidate : fallback;
    }

    function clearElement(element) {
        element.replaceChildren();
    }

    function createElement(document, tagName, className, content) {
        const element = document.createElement(tagName);
        if (className) {
            element.className = className;
        }
        if (content !== undefined) {
            element.textContent = text(content);
        }
        return element;
    }

    function appendIcon(document, parent, className) {
        const icon = createElement(document, 'i', className);
        parent.appendChild(icon);
        return icon;
    }

    function appendIconText(document, parent, iconClass, content) {
        appendIcon(document, parent, iconClass);
        parent.appendChild(document.createTextNode(` ${text(content)}`));
    }

    function appendTextWithLineBreaks(document, parent, value) {
        const lines = text(value).split(/\r?\n/);
        lines.forEach((line, index) => {
            if (index > 0) {
                parent.appendChild(document.createElement('br'));
            }
            parent.appendChild(document.createTextNode(line));
        });
    }

    function createButton(document, className, iconClass, label, onClick) {
        const button = createElement(document, 'button', className);
        button.type = 'button';
        appendIconText(document, button, iconClass, label);
        button.addEventListener('click', onClick);
        return button;
    }

    function createDepartmentBadge(document, department, departmentClass, departmentIcon) {
        const classToken = safeClassToken(departmentClass, 'general');
        const iconToken = safeClassToken(departmentIcon, 'fa-tag');
        const badge = createElement(document, 'span', `badge badge-${classToken}`);
        appendIconText(document, badge, `fa-solid ${iconToken}`, department);
        return badge;
    }

    function createPromptCard(document, item, options) {
        const card = createElement(document, 'div', 'prompt-card');
        card.addEventListener('click', () => options.onOpen(item));

        const header = createElement(document, 'div', 'card-header');
        const headerContent = document.createElement('div');
        headerContent.appendChild(createDepartmentBadge(
            document,
            item.department,
            options.departmentClass,
            options.departmentIcon,
        ));
        headerContent.appendChild(createElement(document, 'div', 'card-title mt-2', item.title));
        header.appendChild(headerContent);

        const description = createElement(document, 'div', 'card-desc', item.summary);
        const footer = createElement(document, 'div', 'card-footer');
        footer.appendChild(createElement(document, 'span', '', `By ${text(item.creator)}`));

        const stats = createElement(document, 'div', 'stats');
        const like = createElement(
            document,
            'span',
            `like-btn${item.userLiked ? ' liked' : ''}`,
        );
        like.dataset.creator = text(item.creator);
        like.dataset.id = text(item.id);
        like.title = '좋아요';
        appendIcon(document, like, `${item.userLiked ? 'fa-solid' : 'fa-regular'} fa-heart`);
        like.appendChild(document.createTextNode(' '));
        like.appendChild(createElement(document, 'span', 'like-count', item.likeCount));
        like.addEventListener('click', event => {
            event.stopPropagation();
            options.onLike(like, item.creator, item.id);
        });
        stats.appendChild(like);

        const uses = createElement(document, 'span');
        uses.title = 'Community Uses';
        appendIconText(document, uses, 'fa-solid fa-globe', item.globalRuns);
        stats.appendChild(uses);

        const updated = createElement(document, 'span');
        updated.title = 'Updated';
        appendIconText(document, updated, 'fa-solid fa-rotate', item.dateUpdated);
        stats.appendChild(updated);

        footer.appendChild(stats);
        card.append(header, description, footer);
        return card;
    }

    function createForumPostCard(document, post, options) {
        const card = createElement(document, 'div', 'forum-post-card');
        card.addEventListener('click', () => options.onOpen(post.id));

        const main = createElement(document, 'div', 'forum-post-main');
        const left = createElement(document, 'div', 'forum-post-left');
        const title = createElement(document, 'div', 'forum-post-title');
        title.appendChild(document.createTextNode(text(post.title)));
        if (Number(post.comment_count) > 0) {
            title.appendChild(document.createTextNode(' '));
            title.appendChild(createElement(
                document,
                'span',
                'comment-count-badge',
                `(${post.comment_count})`,
            ));
        }
        left.appendChild(title);

        if (post.prompt_title) {
            const promptLink = createElement(document, 'div', 'forum-post-link');
            appendIconText(document, promptLink, 'fa-solid fa-link', post.prompt_title);
            left.appendChild(promptLink);
        }

        const metadata = createElement(document, 'div', 'forum-post-meta');
        const author = document.createElement('span');
        appendIconText(document, author, 'fa-solid fa-user-circle', post.author_name);
        metadata.appendChild(author);
        const created = document.createElement('span');
        appendIconText(document, created, 'fa-solid fa-clock', options.formatDate(post.created_at));
        metadata.appendChild(created);

        main.append(left, metadata);
        card.appendChild(main);
        return card;
    }

    function encodePathSegment(value) {
        return encodeURIComponent(text(value)).replace(
            /[!'()*]/g,
            character => `%${character.charCodeAt(0).toString(16).toUpperCase()}`,
        );
    }

    function safeUploadUrl(filename) {
        return `/uploads/${encodePathSegment(filename)}`;
    }

    function renderForumPostDetail(document, container, post, options) {
        clearElement(container);

        const header = createElement(document, 'div', 'forum-post-header');
        header.appendChild(createElement(document, 'h2', '', post.title));
        const metadata = createElement(document, 'div', 'forum-post-meta');
        const author = document.createElement('span');
        appendIconText(document, author, 'fa-solid fa-user', post.author_name);
        metadata.appendChild(author);
        const created = document.createElement('span');
        appendIconText(document, created, 'fa-solid fa-clock', options.formatDate(post.created_at));
        metadata.appendChild(created);
        header.appendChild(metadata);
        container.appendChild(header);

        const content = createElement(document, 'div', 'forum-post-content');
        appendTextWithLineBreaks(document, content, post.content);
        container.appendChild(content);

        if (Array.isArray(post.images) && post.images.length > 0) {
            const images = createElement(document, 'div', 'forum-images');
            post.images.forEach(image => {
                const url = safeUploadUrl(image.filename);
                const imageElement = createElement(document, 'img', 'forum-image');
                imageElement.src = url;
                imageElement.alt = text(image.original_name);
                imageElement.addEventListener('click', () => options.onOpenImage(url));
                images.appendChild(imageElement);
            });
            container.appendChild(images);
        }

        const actions = createElement(document, 'div', 'forum-post-actions');
        actions.appendChild(createButton(
            document,
            'btn-text comment-action-btn',
            'fa-solid fa-pen',
            '수정',
            () => options.onEdit(post.id, post.title, post.content),
        ));
        const deleteButton = createButton(
            document,
            'btn-text',
            'fa-solid fa-trash',
            '삭제',
            () => options.onDelete(post.id),
        );
        deleteButton.style.color = '#f87171';
        actions.appendChild(deleteButton);
        container.appendChild(actions);
    }

    function renderLinkedPrompt(document, container, linkedPrompt, options) {
        clearElement(container);
        if (!linkedPrompt) {
            container.classList.add('hidden');
            return;
        }

        const row = createElement(document, 'div', 'linked-prompt-row');
        const header = createElement(document, 'div', 'linked-prompt-header');
        appendIconText(document, header, 'fa-solid fa-link', '연결된 프롬프트 카드');
        row.appendChild(header);

        const title = createElement(document, 'div', 'linked-prompt-title');
        title.appendChild(createDepartmentBadge(
            document,
            linkedPrompt.department,
            options.departmentClass,
            options.departmentIcon,
        ));
        const name = createElement(
            document,
            'strong',
            'linked-prompt-name',
            linkedPrompt.title,
        );
        name.title = text(linkedPrompt.title);
        title.appendChild(name);

        const creator = createElement(
            document,
            'span',
            'text-secondary',
            `by ${text(linkedPrompt.creator_id)}`,
        );
        creator.style.fontSize = '0.8rem';
        title.appendChild(creator);
        title.appendChild(createButton(
            document,
            'btn-open-card',
            'fa-solid fa-external-link',
            '카드 열기',
            () => options.onOpen(linkedPrompt.creator_id, linkedPrompt.prompt_id),
        ));
        row.appendChild(title);
        container.appendChild(row);
        container.classList.remove('hidden');
    }

    function renderForumComments(document, container, comments, options) {
        clearElement(container);
        if (comments.length === 0) {
            const empty = createElement(
                document,
                'div',
                'text-secondary text-center',
                '등록된 댓글이 없습니다. 첫 댓글을 남겨보세요!',
            );
            empty.style.padding = '1rem 0';
            container.appendChild(empty);
            return;
        }

        comments.forEach(comment => {
            const item = createElement(document, 'div', 'comment-item');
            const header = createElement(document, 'div', 'comment-header');
            const authorArea = createElement(document, 'div', 'comment-author-area');
            const author = createElement(document, 'span', 'comment-author');
            appendIconText(document, author, 'fa-solid fa-user-circle', comment.author_name);
            authorArea.appendChild(author);
            if (
                options.postAuthorIp
                && comment.author_ip
                && options.postAuthorIp === comment.author_ip
            ) {
                authorArea.appendChild(createElement(document, 'span', 'author-badge', '글쓴이'));
            }
            header.appendChild(authorArea);
            header.appendChild(createElement(
                document,
                'span',
                'comment-date',
                options.formatDate(comment.created_at),
            ));
            item.appendChild(header);

            const body = createElement(document, 'div', 'comment-body');
            appendTextWithLineBreaks(document, body, comment.content);
            item.appendChild(body);

            const actions = createElement(document, 'div', 'comment-actions');
            actions.appendChild(createButton(
                document,
                'btn-text comment-action-btn',
                'fa-solid fa-pen',
                '수정',
                () => options.onEdit(options.postId, comment.id, comment.content),
            ));
            actions.appendChild(createButton(
                document,
                'btn-text comment-action-btn comment-delete-btn',
                'fa-solid fa-xmark',
                '삭제',
                () => options.onDelete(options.postId, comment.id),
            ));
            item.appendChild(actions);
            container.appendChild(item);
        });
    }

    function renderDepartmentBadge(document, container, department, departmentClass, departmentIcon) {
        clearElement(container);
        const iconToken = safeClassToken(departmentIcon, 'fa-tag');
        appendIconText(document, container, `fa-solid ${iconToken}`, department);
        container.className = `badge badge-${safeClassToken(departmentClass, 'general')}`;
    }

    function renderPromptContent(document, container, promptContent, ragContent) {
        clearElement(container);
        const promptText = text(promptContent);
        if (!ragContent) {
            container.textContent = promptText;
            return;
        }

        const ragPattern = /\{\s*rag\s*\}/gi;
        let lastIndex = 0;
        let match;
        let matched = false;

        while ((match = ragPattern.exec(promptText)) !== null) {
            matched = true;
            container.appendChild(document.createTextNode(promptText.slice(lastIndex, match.index)));
            const tag = createElement(document, 'span', 'rag-tag', match[0]);
            const content = createElement(document, 'span', 'rag-content hidden', ragContent);
            tag.addEventListener('click', () => {
                tag.classList.add('hidden');
                content.classList.remove('hidden');
            });
            content.addEventListener('click', () => {
                content.classList.add('hidden');
                tag.classList.remove('hidden');
            });
            container.append(tag, content);
            lastIndex = match.index + match[0].length;
        }

        if (!matched) {
            container.textContent = promptText;
            return;
        }

        container.appendChild(document.createTextNode(promptText.slice(lastIndex)));
    }

    function buildImportProtocolUrl(prompt, toolsBase64) {
        const params = new URLSearchParams();
        params.set('id', text(prompt.id));
        params.set('creator', text(prompt.creator));
        params.set('tools', text(toolsBase64));
        return `lmreplacer://import?${params.toString()}`;
    }

    return {
        buildImportProtocolUrl,
        createForumPostCard,
        createPromptCard,
        renderDepartmentBadge,
        renderForumComments,
        renderForumPostDetail,
        renderLinkedPrompt,
        renderPromptContent,
        safeUploadUrl,
    };
}));
