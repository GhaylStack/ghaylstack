import assert from 'node:assert/strict';
import test from 'node:test';
import { selectTenantMark } from '../src/tenant-mark.ts';

const origin = 'https://api.example.invalid';
const regular = '/art/shore-day.png';
const day = origin + regular;
const night = origin + '/art/shore-night.png';
const otherFields = {
  logoUrl: '/art/other-day.png',
  logoDarkUrl: '/art/other-night.png',
  faviconUrl: '/art/favicon.png',
};

function theme(brandAssets) {
  return {
    lightPalette: { primary: '#065C51', background: '#F3FBFA', surface: '#FFFFFF' },
    darkPalette: { primary: '#B8EEE1', background: '#10231F', surface: '#1D322D' },
    brandAssets,
  };
}

// Undefined signals that the caller should display its packaged image.
function checkModes(dto, lightMark, darkMark, apiOrigin = origin) {
  assert.equal(selectTenantMark(dto, false, apiOrigin), lightMark, 'light mode');
  assert.equal(selectTenantMark(dto, true, apiOrigin), darkMark, 'dark mode');
}

test('a parsed theme uses the nested marks across light, dark and light again', () => {
  const dto = JSON.parse(`{
    "lightPalette": { "primary": "#126B70", "background": "#FEFAE5", "surface": "#FFFEF7" },
    "darkPalette": { "primary": "#82CFD4", "background": "#120F1A", "surface": "#231D31" },
    "brandAssets": {
      "logoUrl": "/art/shore-day.png",
      "logoDarkUrl": "https://api.example.invalid/art/shore-night.png",
      "faviconUrl": "/art/favicon.png"
    },
    "logoUrl": "/art/other-day.png",
    "logoDarkUrl": "/art/other-night.png"
  }`);

  checkModes(dto, day, night);
  assert.equal(selectTenantMark(dto, false, origin), day, 'returning to light mode');
});

test('upload keys resolve at the configured origin root in either slot', () => {
  const apiOrigin = 'https://api.example.invalid:9443';
  const key = 'uploads/tenanttheme/0123456789abcdef0123456789abcdef_shore.png';
  const uploaded = apiOrigin + '/' + key;
  const absolute = apiOrigin + '/art/regular.png';

  checkModes(theme({ logoUrl: key }), uploaded, uploaded, apiOrigin);
  checkModes(theme({ logoUrl: absolute, logoDarkUrl: key }), absolute, uploaded, apiOrigin);
});

test('absent themes and malformed containers leave both modes on the packaged mark', () => {
  for (const dto of [undefined, null, {}, { ...otherFields }]) {
    checkModes(dto, undefined, undefined);
  }
  for (const assets of [undefined, null, false, 1, regular, [{ logoUrl: regular }], {}]) {
    checkModes({ ...theme(assets), ...otherFields }, undefined, undefined);
  }
});

test('favicon, upload data and top-level fields cannot supply missing marks', () => {
  const assets = {
    faviconUrl: '/art/favicon.png',
    logoUpload: { url: regular },
    logoDarkUpload: { url: night },
  };
  checkModes({ ...theme(assets), ...otherFields }, undefined, undefined);
  checkModes({ ...theme({ logoUrl: regular }), ...otherFields }, day, day);
  checkModes({ ...theme({ logoDarkUrl: night }), ...otherFields }, undefined, night);
});

test('omitted nested fields preserve the direction of fallback', () => {
  checkModes(theme({ logoUrl: regular, logoDarkUrl: night }), day, night);
  checkModes(theme({ logoUrl: regular }), day, day);
  checkModes(theme({ logoDarkUrl: night }), undefined, night);
  checkModes(theme({}), undefined, undefined);
});

test('an Arabic filename is valid as a regular mark, dark mark and fallback', () => {
  const path = '/art/شعار.png';
  const expected = origin + '/art/' + encodeURIComponent('شعار.png');
  const fallback = theme({ logoUrl: path, logoDarkUrl: '/art/ma\u0085rk.png' });
  const preferred = theme({ logoUrl: regular, logoDarkUrl: path });

  for (const [dto, dark] of [[fallback, false], [fallback, true], [preferred, true]]) {
    const selected = selectTenantMark(dto, dark, origin);
    assert.equal(typeof selected, 'string');
    // Compare absolute URLs so either literal or percent-encoded Arabic is usable.
    assert.equal(new URL(selected).href, expected);
  }
});

const unusable = [
  ['null', null],
  ['an empty string', ''],
  ['only spaces', '   '],
  ['a boolean', true],
  ['a number', 42],
  ['an array containing a valid path', [regular]],
  ['an object containing a valid URI', { uri: night }],
  ['a different HTTPS host', 'https://cdn.example.invalid/art/mark.png'],
  ['a different port', 'https://api.example.invalid:8443/art/mark.png'],
  ['a different scheme', 'http://api.example.invalid/art/mark.png'],
  ['a network path to another host', '//cdn.example.invalid/art/mark.png'],
  ['user information on the allowed host', 'https://guest@api.example.invalid/art/mark.png'],
  ['a non-web scheme', 'file:///art/mark.png'],
  ['an inline image', 'data:image/png;base64,AAAA'],
  ['a fragment on an absolute URI', origin + '/art/mark.png#symbol'],
  ['a fragment on a relative path', '/art/mark.png#symbol'],
  ['a backslash in a path', '/art\\mark.png'],
  ['a tab inside a path', '/art/ma\trk.png'],
  ['a trailing newline', '/art/mark.png\n'],
  ['a null character', '/art/ma\u0000rk.png'],
  ['DEL (U+007F)', '/art/ma\u007Frk.png'],
  ['the first C1 control (U+0080)', '/art/ma\u0080rk.png'],
  ['the C1 next line control (U+0085)', '/art/ma\u0085rk.png'],
  ['the final C1 control (U+009F)', '/art/ma\u009Frk.png'],
];

for (const [description, invalid] of unusable) {
  test('each slot independently rejects ' + description, () => {
    checkModes(theme({ logoUrl: regular, logoDarkUrl: invalid }), day, day);
    checkModes(theme({ logoUrl: invalid, logoDarkUrl: night }), undefined, night);
    checkModes(theme({ logoUrl: invalid, logoDarkUrl: invalid }), undefined, undefined);
  });
}
