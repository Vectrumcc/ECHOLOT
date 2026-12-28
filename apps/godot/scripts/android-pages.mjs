// Names the libraries of an app that phones with memory pages of 16 KB cannot load:  node android-pages.mjs app.apk
// Every part of a library that goes into memory (LOAD) has to say that it lies at a multiple of 16 KB, or more.
import { readFileSync } from 'node:fs'
import { inflateRawSync } from 'node:zlib'

const zip = readFileSync(process.argv[2])
const end = zip.lastIndexOf(Buffer.from('PK\x05\x06', 'latin1'))
let at = zip.readUInt32LE(end + 16), seen = 0
for (let n = zip.readUInt16LE(end + 10); n > 0; n--) {
  const [long, extra, comment] = [zip.readUInt16LE(at + 28), zip.readUInt16LE(at + 30), zip.readUInt16LE(at + 32)]
  const name = zip.toString('latin1', at + 46, at + 46 + long)
  if (name.endsWith('.so')) check(name, content(at))
  at += 46 + long + extra + comment
}
if (seen === 0) console.log('there is no library at all')

function content(entry) {
  const local = zip.readUInt32LE(entry + 42)
  const start = local + 30 + zip.readUInt16LE(local + 26) + zip.readUInt16LE(local + 28)
  const bytes = zip.subarray(start, start + zip.readUInt32LE(entry + 20))
  return zip.readUInt16LE(entry + 10) === 0 ? bytes : inflateRawSync(bytes)
}

function check(name, elf) {
  seen++
  if (elf.toString('latin1', 0, 5) !== '\x7fELF\x02') {
    console.log(`${name}: no library of 64 bit`)
    return
  }
  const [table, size, count] = [Number(elf.readBigUInt64LE(32)), elf.readUInt16LE(54), elf.readUInt16LE(56)]
  for (let i = 0; i < count; i++) {
    const part = table + i * size
    const load = elf.readUInt32LE(part) === 1
    if (load && elf.readBigUInt64LE(part + 48) % 16384n !== 0n) {
      console.log(name)
      return
    }
  }
}
