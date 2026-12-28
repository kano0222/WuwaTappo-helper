const assert = require('node:assert/strict');
const syncRelease = require('../scripts/sync-release.cjs');

const stable = {
    draft: false, prerelease: false, tag_name: 'v1.2.3',
    assets: [{name: 'WuwaTappoHelper-win-x64.zip', state: 'uploaded'}]
};
const notice = {id: 'maintenance', zh: {title: '维护', body: '内容'}};
const result = syncRelease([notice], stable);
assert.equal(result[0].latestVersion, '1.2.3');
assert.equal(result[0].maxVersion, '0.0.0');
assert.ok(result[0].en.title && result[0].en.body);
assert.deepEqual(result.slice(1), [notice]);
assert.deepEqual(syncRelease(result, stable), result);
const next = syncRelease(result, {...stable, tag_name: 'v1.2.4'});
assert.equal(next[0].latestVersion, '1.2.4');
assert.deepEqual(next.slice(1), [notice]);
for (const invalid of [{draft:true}, {prerelease:true}, {tag_name:'v1.2.4-beta.1'},
    {assets:[]}, {assets:[{...stable.assets[0], state:'starter'}]}]) {
    assert.throws(() => syncRelease(result, {...stable, ...invalid}));
}
assert.throws(() => syncRelease({}, stable));
console.log('PASS: stable release sync');
