# Pulse clip links

The server behind **Share link** in Pulse's Clips page. A shared clip gets a short link (`https://<host>/c/Ab3dEf9h`)
whose page Discord shows as a video player, at full quality, with no Nitro needed. Links last 7 days.

## Why it can't cost anything

It runs entirely on Cloudflare's **free Workers plan**. That plan has no card on file and can't be billed: when a free
limit is reached, requests fail for the rest of the day instead of costing money. Don't upgrade the account to
Workers Paid, which would replace those hard limits with billing.

What it uses, against the free limits:

| | Free limit | Pulse's own limit |
|---|---|---|
| Storage (SQLite in Durable Objects) | 5 GB | Turns new uploads away past 4 GB; clips delete themselves after 7 days |
| Requests | 100,000 a day | – |
| Uploads | – | 40 clips and 2 GB per address per day |

## How it works

- `src/index.js` is the Worker. Each shared clip is its own Durable Object (`Clip`) holding the video in 1 MB pieces,
  its picture and its details, with an alarm that deletes it when it expires. `Ledger` counts what's stored and the
  uploads per address.
- Pulse starts an upload (`POST /api/clips`), sends 8 MB parts (`PUT /api/clips/<id>/parts/<n>`), finishes it
  (`POST …/complete`), then sends the picture. The token it gets back lets it delete the clip early.
- `/c/<id>` is the page (with the `og:video` tags Discord reads), `/v/<id>.mp4` streams the video with range
  requests, `/t/<id>.jpg` is the picture.
- Older links (`/c/<6>-<6>`, videos on Catbox) still open.

## Deploying

`.github/workflows/clip-links.yml` tests the Worker on every change (`test/test.mjs`, Cloudflare's local runtime)
and, on `main`, deploys it with the repository secrets `CLOUDFLARE_API_TOKEN` (the "Edit Cloudflare Workers"
template) and `CLOUDFLARE_ACCOUNT_ID`. After deploying it shares a 60 MB clip on the live server, watches it back
and deletes it (`test/live.mjs`).
