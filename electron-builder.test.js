// The electron-builder settings for a TEST installer, used by build-electron.ps1 -Test.
// Same as "build" in package.json, except that it is numbered by "testVersion" instead of "version", so building a test
// installer never uses up a live number. TEST is in the file name from the start: a test build can therefore never overwrite
// a live installer that happens to have the same number.
const { build, testVersion } = require('./package.json');

module.exports = {
  ...build,
  extraMetadata: { ...build.extraMetadata, version: testVersion },
  nsis: { ...build.nsis, artifactName: '${productName} Setup ${version} TEST.${ext}' },
  portable: { ...build.portable, artifactName: '${productName}-${version}-portable TEST.${ext}' },
};
