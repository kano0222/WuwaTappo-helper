const fs = require('node:fs');

function syncRelease(items, release) {
    if (!Array.isArray(items)) throw new Error('Expected an announcement array');
    if (release.draft !== false || release.prerelease !== false ||
        !/^v(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$/.test(release.tag_name) ||
        !release.assets.some(asset => asset.name === 'WuwaTappoHelper-win-x64.zip' && asset.state === 'uploaded'))
        throw new Error('Expected a published stable release with the Windows package');
    const latestVersion = release.tag_name.slice(1);
    // Keep the array readable by old clients, which validate text before filtering by version.
    return [{
        id: 'helper.latest', maxVersion: '0.0.0', latestVersion,
        en: { title: 'Wuwa Tappo Helper', body: 'v' + latestVersion }
    }, ...items.filter(item => item.id !== 'helper.latest')];
}

if (require.main === module) {
    const file = 'announcement.json';
    const items = JSON.parse(fs.readFileSync(file, 'utf8'));
    const release = JSON.parse(fs.readFileSync(0, 'utf8'));
    const updated = syncRelease(items, release);
    fs.writeFileSync(file, JSON.stringify(updated, null, 2) + '\n');
}

module.exports = syncRelease;
