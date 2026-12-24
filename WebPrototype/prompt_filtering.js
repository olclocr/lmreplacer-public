(function attachPromptFiltering(root, factory) {
    const api = factory();
    if (typeof module === 'object' && module.exports) {
        module.exports = api;
    }
    root.LmrPromptFiltering = api;
}(typeof globalThis !== 'undefined' ? globalThis : this, function createPromptFiltering() {
    function selectPrompts(prompts, query, department, sort) {
        const normalizedQuery = query.toLowerCase();
        let filtered = prompts.filter(item =>
            item.title.toLowerCase().includes(normalizedQuery) ||
            item.summary.toLowerCase().includes(normalizedQuery) ||
            item.description.toLowerCase().includes(normalizedQuery) ||
            item.creator.toLowerCase().includes(normalizedQuery)
        );
        if (department !== 'all') {
            filtered = filtered.filter(item => item.department === department);
        }
        filtered.sort((a, b) => {
            if (sort === 'newest') return new Date(b.dateCreated) - new Date(a.dateCreated);
            if (sort === 'updated') return new Date(b.dateUpdated) - new Date(a.dateUpdated);
            if (sort === 'total_runs') return b.totalRuns - a.totalRuns;
            if (sort === 'likes') return b.likeCount - a.likeCount;
            return 0;
        });
        return filtered;
    }
    return { selectPrompts };
}));
