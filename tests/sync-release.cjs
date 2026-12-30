const assert = require('node:assert/strict');
const syncRelease = require('../scripts/sync-release.cjs');

const name = 'WuwaTappoHelper-win-x64.zip';
const published = tag => ({
    draft: false, prerelease: false, tag_name: tag,
    assets: [{name, state: 'uploaded', size: 1234, digest: 'sha256:' + 'a'.repeat(64),
        browser_download_url: 'https://github.com/kano0222/WuwaTappo-helper/releases/download/' + tag + '/' + name}]
});
const stable = published('v1.2.3');
const asset = stable.assets[0];
const notice = {id: 'maintenance', zh: {title: '维护', body: '内容'}};
const result = syncRelease([notice], stable);
assert.equal(result[0].latestVersion, '1.2.3');
assert.equal(result[0].maxVersion, '0.0.0');
assert.deepEqual(result[0].package, {url: asset.browser_download_url, size: asset.size, digest: asset.digest});
assert.ok(result[0].en.title && result[0].en.body);
assert.deepEqual(result.slice(1), [notice]);
assert.deepEqual(syncRelease(result, stable), result);
const next = syncRelease(result, published('v1.2.4'));
assert.equal(next[0].latestVersion, '1.2.4');
assert.deepEqual(next.slice(1), [notice]);
for (const invalid of [{draft:true}, {prerelease:true}, published('v1.2.4-beta.1'),
    {tag_name:'v1.2.4'}, {assets:[asset, asset]},
    {assets:[]}, {assets:[{...stable.assets[0], state:'starter'}]}]) {
    assert.throws(() => syncRelease(result, {...stable, ...invalid}));
}
for (const invalid of [{size:0}, {size:1.5}, {size:16777217}, {digest:undefined}, {digest:'sha256:abc'},
    {browser_download_url:asset.browser_download_url.replace('github.com', 'example.org')}]) {
    assert.throws(() => syncRelease(result, {...stable, assets:[{...asset, ...invalid}]}));
}
assert.throws(() => syncRelease({}, stable));
console.log('PASS: stable release sync');
