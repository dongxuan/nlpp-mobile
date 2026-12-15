// Run with Node 22.13+ from the repository root. Exercise the actual bridge with mock kit services.
import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { stripTypeScriptTypes } from 'node:module'
import test from 'node:test'

function loadKitModule(path, kits) {
  const source = readFileSync(path, 'utf8').replace(/^import .+;$/gm, '').replace(/^export /gm, '')
  const name = path.endsWith('.etslib') ? 'RegisterLovePlusBridge' : 'LovePlusHost'
  return Function(...Object.keys(kits), stripTypeScriptTypes(source) + '\nreturn ' + name)(...Object.values(kits))
}

function fixture() {
  const handlers = new Map()
  const emitter = {
    on: (id, fn) => handlers.set(id, fn),
    off: id => handlers.delete(id),
    emit: (id, data) => handlers.get(id)?.(data)
  }
  const messages = []
  const files = []
  const bounds = { left: 200, top: 50, width: 1450, height: 2050 }
  const window = {
    ...emitter,
    getWindowProperties: () => ({ displayId: 1, windowRect: bounds })
  }
  const display = {
    ...emitter,
    isFoldable: () => true,
    FoldStatus: { FOLD_STATUS_HALF_FOLDED: 3 },
    getFoldStatus: () => 3,
    getCurrentFoldCreaseRegion: () => ({ displayId: 1,
      creaseRects: [{ left: 0, top: 1024, width: 2416, height: 162 }] }),
    getDefaultDisplaySync: () => ({ id: 1, getLiveCreaseRegion: () => ({ displayId: 1,
      creaseRects: [{ left: 1024, top: 0, width: 162, height: 2416 }] }) })
  }
  const fs = {
    TaskSignal: class { cancel() { this.cancelled = true } },
    unlink: async path => files.push(path),
    copy: async (uri, path, options) => {
      assert.equal(uri, 'file://docs/input.lpk')
      assert.equal(path, 'file://cache/selected-test.lpk')
      options.progressListener({ processedSize: 16 * 1048576 })
    }
  }
  const picker = {
    DocumentSelectOptions: class {},
    DocumentViewPicker: class { async select() { return ['file://docs/input.lpk'] } }
  }
  const storage = new Map()
  const Host = loadKitModule('tools/openharmony/LovePlusHost.ets', {
    AppStorage: storage, APP_KEY_SAFEAREA_RECT: 'safe', APP_KEY_NAVIGATION_MARGIN: 'margin',
    emitter, display, fs, picker, fileUri: { getUriFromPath: path => 'file://' + path },
    Tuanjie: { TuanjieSendMessage: (...args) => messages.push(args) }
  })
  const register = loadKitModule('Assets/Plugins/OpenHarmony/LovePlusBridge.etslib', { emitter })
  const host = new Host()
  host.attach({}, { getMainWindowSync: () => window })
  return { host, bounds, storage, bridge: register().LovePlusBridge, emitter, handlers, messages, files, fs, display, picker }
}

test('fold changes, split window offsets and teardown', () => {
  const { host, bridge, display, emitter, messages, handlers } = fixture()
  bridge.watch('LovePlus UI')
  assert.deepEqual(messages[0].slice(0, 2), ['LovePlus UI', 'OnFoldChanged'])
  assert.deepEqual(JSON.parse(messages[0][2]),
    { width: 1450, height: 2050, left: 824, top: -50, right: 986, bottom: 2366 })
  display.getDefaultDisplaySync = () => ({ id: 1,
    getLiveCreaseRegion: display.getCurrentFoldCreaseRegion })
  emitter.emit('windowRectChange')
  assert.deepEqual(JSON.parse(messages[1][2]),
    { width: 1450, height: 2050, left: -200, top: 974, right: 2216, bottom: 1136 })
  display.getFoldStatus = () => 1
  emitter.emit('foldStatusChange')
  assert.equal(JSON.parse(messages[2][2]).right, 0)
  host.detach()
  assert.equal(handlers.size, 0)
})

test('Mate X7 full window uses the live crease in both measured orientations', () => {
  const { bounds, bridge, display, emitter, messages } = fixture()
  Object.assign(bounds, { left: 0, top: 0, width: 2210, height: 2416 })
  bridge.watch('LovePlus UI')
  assert.deepEqual(JSON.parse(messages[0][2]),
    { width: 2210, height: 2416, left: 1024, top: 0, right: 1186, bottom: 2416 })
  Object.assign(bounds, { width: 2416, height: 2210 })
  display.getDefaultDisplaySync = () => ({ id: 1,
    getLiveCreaseRegion: display.getCurrentFoldCreaseRegion })
  emitter.emit('windowRectChange')
  assert.deepEqual(JSON.parse(messages[1][2]),
    { width: 2416, height: 2210, left: 0, top: 1024, right: 2416, bottom: 1186 })
  display.getFoldStatus = () => 2
  Object.assign(bounds, { width: 1080, height: 2444 })
  emitter.emit('foldStatusChange')
  assert.deepEqual(JSON.parse(messages[2][2]),
    { width: 1080, height: 2444, left: 0, top: 0, right: 0, bottom: 0 })
})

test('translate a live crease to a window with an inset engine surface', () => {
  const { bridge, storage, messages } = fixture()
  storage.set('safe', { left: 10, top: 52, width: 1430, height: 1998 })
  storage.set('margin', { left: 4, top: 0, right: 4, bottom: 60 })
  bridge.watch('LovePlus UI')
  assert.deepEqual(JSON.parse(messages[0][2]),
    { width: 1426, height: 1938, left: 810, top: -102, right: 972, bottom: 2314 })
})

test('selected document copied, reported and handed off to importer', async () => {
  const { bridge, messages, files } = fixture()
  bridge.choose('Player', 'cache/selected-test.lpk')
  await new Promise(setImmediate)
  assert.deepEqual(messages, [['Player', 'OnPackCopyProgress', '16'], ['Player', 'OnPackSelected', 'cache/selected-test.lpk']])
  assert.deepEqual(files, [])
})

test('cancel during copy cleans only the sandbox copy and permits retry', async () => {
  const { bridge, messages, files, fs, picker } = fixture()
  fs.copy = async (_, __, options) => {
    bridge.cancel()
    assert.equal(options.copySignal.cancelled, true)
    throw Error('cancelled')
  }
  bridge.choose('Player', 'cache/selected-test.lpk')
  await new Promise(setImmediate)
  assert.equal(messages[0][1], 'OnPackError')
  assert.deepEqual(files, ['cache/selected-test.lpk'])
  picker.DocumentViewPicker = class { async select() { return [] } }
  bridge.choose('Player', 'cache/selected-next.lpk')
  await new Promise(setImmediate)
  assert.deepEqual(messages[1], ['Player', 'OnPackSelected', ''])
})
