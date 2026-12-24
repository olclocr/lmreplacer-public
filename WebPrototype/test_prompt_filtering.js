'use strict';

const assert = require('node:assert/strict');
const test = require('node:test');
const { selectPrompts } = require('./prompt_filtering.js');

const prompts = Object.freeze([
    Object.freeze({ id: 'a', title: 'Alpha', summary: 'first', description: 'description needle', creator: 'Alice', department: '일반', dateCreated: '2026-01-01', dateUpdated: '2026-03-01', totalRuns: 10, likeCount: 1 }),
    Object.freeze({ id: 'b', title: 'Beta', summary: 'summary needle', description: 'second', creator: 'Bob', department: '신경계', dateCreated: '2026-02-01', dateUpdated: '2026-01-01', totalRuns: 5, likeCount: 9 }),
    Object.freeze({ id: 'c', title: 'Gamma', summary: 'last', description: 'third', creator: 'Carol needle', department: '일반', dateCreated: '2026-03-01', dateUpdated: '2026-02-01', totalRuns: 20, likeCount: 5 })
]);
const ids = items => items.map(item => item.id);

test('search uses title, summary, description and creator without changing query whitespace', () => {
    for (const [query, expected] of [['ALPHA', ['a']], ['summary', ['b']], ['description', ['a']], ['CAROL', ['c']], ['needle', ['a', 'b', 'c']], [' Alpha ', []], ['', ['a', 'b', 'c']], ['absent', []]]) {
        assert.deepEqual(ids(selectPrompts(prompts, query, 'all', 'unknown')), expected);
    }
});

test('department filtering composes with search and keeps exact department matching', () => {
    assert.deepEqual(ids(selectPrompts(prompts, 'needle', '일반', 'newest')), ['c', 'a']);
    assert.deepEqual(ids(selectPrompts(prompts, '', '신경계', 'newest')), ['b']);
    assert.deepEqual(selectPrompts(prompts, '', 'missing', 'newest'), []);
    assert.deepEqual(selectPrompts(prompts, '', ' 일반 ', 'newest'), []);
});

test('all supported sort orders and unknown-sort stability retain the existing order', () => {
    for (const [sort, expected] of [['newest', ['c', 'b', 'a']], ['updated', ['a', 'c', 'b']], ['total_runs', ['c', 'a', 'b']], ['likes', ['b', 'c', 'a']], ['unknown', ['a', 'b', 'c']]]) {
        assert.deepEqual(ids(selectPrompts(prompts, '', 'all', sort)), expected);
    }
});

test('ties, invalid dates and numeric strings retain native comparison semantics', () => {
    const tied = prompts.map(item => ({ ...item, dateCreated: '', totalRuns: '10', likeCount: 1 }));
    for (const sort of ['newest', 'total_runs', 'likes']) {
        assert.deepEqual(ids(selectPrompts(tied, '', 'all', sort)), ['a', 'b', 'c']);
    }
    tied[1].totalRuns = '11';
    assert.deepEqual(ids(selectPrompts(tied, '', 'all', 'total_runs')), ['b', 'a', 'c']);
});

test('selection returns a new array and preserves input order and object identity across repeats', () => {
    const selected = selectPrompts(prompts, '', 'all', 'likes');
    assert.notStrictEqual(selected, prompts);
    assert.strictEqual(selected[0], prompts[1]);
    assert.deepEqual(ids(prompts), ['a', 'b', 'c']);
    assert.deepEqual(selectPrompts(prompts, '', 'all', 'likes'), selected);
    assert.deepEqual(selectPrompts([], '', 'all', 'newest'), []);
});

test('malformed mapped input stays visible as failure instead of silently producing empty results', () => {
    assert.throws(() => selectPrompts(null, '', 'all', 'newest'), TypeError);
    assert.throws(() => selectPrompts([{ title: null }], 'x', 'all', 'newest'), TypeError);
    assert.throws(() => selectPrompts(prompts, null, 'all', 'newest'), TypeError);
});
