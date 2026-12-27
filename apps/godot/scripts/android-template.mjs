// Copies an export template of Godot for Android and makes its start screen black:
//   node android-template.mjs android_release.apk copy.apk
// Android 12 and later show the background of the icon at the start. Before that the colour comes from the style Theme.SplashScreen,
// and it is white on a phone in light mode. Godot can change that only with a Gradle build, so the value is replaced in the file.
import { copyFileSync, readFileSync, writeFileSync } from 'node:fs'
import { crc32 } from 'node:zlib'

const [from, to] = process.argv.slice(2)
copyFileSync(from, to)
const zip = readFileSync(to)

/** Entry of the archive in its list at the end. */
function entry(name) {
  const end = zip.lastIndexOf(Buffer.from('PK\x05\x06', 'latin1'))
  let at = zip.readUInt32LE(end + 16)
  for (let n = zip.readUInt16LE(end + 10); n > 0; n--) {
    const [long, extra, comment] = [zip.readUInt16LE(at + 28), zip.readUInt16LE(at + 30), zip.readUInt16LE(at + 32)]
    if (zip.toString('latin1', at + 46, at + 46 + long) === name) return at
    at += 46 + long + extra + comment
  }
  throw new Error(`${name} is not in ${from}`)
}

const list = entry('resources.arsc')
const local = zip.readUInt32LE(list + 42)
// Android wants this file uncompressed, so it can be changed in place.
if (zip.readUInt16LE(list + 10) !== 0) throw new Error('resources.arsc is compressed')
const start = local + 30 + zip.readUInt16LE(local + 26) + zip.readUInt16LE(local + 28)
const table = zip.subarray(start, start + zip.readUInt32LE(list + 24))

// A value is 8 bytes: its size, a zero, its type, its content. "?android:colorBackground" becomes the colour #ff000000.
const [white, black] = ['0800000231000101', '0800001c000000ff'].map(hex => Buffer.from(hex, 'hex'))
// Before the value stands the number of the attribute windowSplashScreenBackground, 0x7f03….
let changed = 0
for (let at = table.indexOf(white); at >= 0; at = table.indexOf(white, at + 8)) {
  if (table.readUInt16LE(at - 2) !== 0x7f03) continue
  black.copy(table, at)
  changed++
}
if (changed !== 1) throw new Error(`the colour of the start screen stands ${changed} times in ${from}, expected once`)
const sum = crc32(table)
zip.writeUInt32LE(sum, list + 16)
if ((zip.readUInt16LE(local + 6) & 8) === 0) zip.writeUInt32LE(sum, local + 14)
writeFileSync(to, zip)
