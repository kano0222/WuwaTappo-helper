const fs = require('node:fs');
const packageName = 'WuwaTappoHelper-win-x64.zip';

function syncRelease(items, release) {
    if (!Array.isArray(items)) throw new Error('Expected an announcement array');
    if (release.draft !== false || release.prerelease !== false ||
        !/^v(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$/.test(release.tag_name) ||
        !Array.isArray(release.assets))
        throw new Error('Expected a published stable release with the Windows package');
    const latestVersion = release.tag_name.slice(1);
    const packages = release.assets.filter(asset => asset.name === packageName);
    if (packages.length !== 1 || packages[0].state !== 'uploaded')
        throw new Error('Expected exactly one uploaded Windows package');
    const {browser_download_url: url, size, digest} = packages[0];
    if (url !== 'https://github.com/kano0222/WuwaTappo-helper/releases/download/' + release.tag_name + '/' + packageName ||
        !Number.isSafeInteger(size) || size <= 0 || size > 16 * 1024 * 1024 ||
        typeof digest !== 'string' || !/^sha256:[a-fA-F0-9]{64}$/.test(digest))
        throw new Error('Invalid Windows package URL, size or SHA-256');
    // Keep the array readable by old clients, which validate text before filtering by version.
    return [{
        id: 'helper.latest', maxVersion: '0.0.0', latestVersion,
        package: {url, size, digest},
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
