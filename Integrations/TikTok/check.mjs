import { TikTokLiveConnection } from 'tiktok-live-connector';

const users = JSON.parse(await new Response(process.stdin).text());
const results = Object.create(null);
setTimeout(() => {
  console.log(JSON.stringify(results));
  process.exit(0);
}, 50000).unref();
async function worker() {
  while (users.length) {
    const name = users.shift();
    results[name] = null;
    try {
      const client = new TikTokLiveConnection(name);
      if (await client.fetchIsLive()) {
        const id = await client.fetchRoomId();
        if (!/^[1-9]\d+$/.test(id)) throw new Error('Invalid room');
        results[name] = String(id);
      } else delete results[name];
    } catch {
      results[name] = null;
    }
  }
}
await Promise.all(Array.from({length: 4}, worker));
console.log(JSON.stringify(results));
process.exit(0);
