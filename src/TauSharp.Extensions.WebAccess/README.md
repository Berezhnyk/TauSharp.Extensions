# Web access for TauSharp

Lets [TauSharp](https://github.com/Berezhnyk/TauSharp) search the web and read web pages. It works right after the installation, without an account.

```sh
tausharp install nuget:TauSharp.Extensions.WebAccess
```

In the desktop app, find it under **Settings > Extensions > Find more**. Then just ask, for example "What changed in the latest version of Avalonia?".

## What the agent gets

| Tool | |
|---|---|
| `web_search` | Titles, addresses and excerpts. Can be limited to recent pages and to certain domains. |
| `web_fetch` | The text of a web page, PDF or text file, as Markdown. Long pages come in parts. |

Pages that need a sign-in or JavaScript cannot be read, and some sites, such as Stack Overflow, refuse programs. Files can have up to 10 MB.

## Choose the search service

Open **Settings > Web access** in the desktop app, or type `/settings` in the terminal and choose **Web access**. `/web-search` asks for the service in a conversation.

| Service | |
|---|---|
| [Exa](https://exa.ai) | The default. Works without an account for a limited number of searches, and with an API key for more. |
| [Brave Search](https://brave.com/search/api/) | Needs an API key. |
| [SearXNG](https://docs.searxng.org) | Your own server. Its `settings.yml` must list `json` under `search.formats`. |

Keys are kept with your other sign-ins. The environment variables `EXA_API_KEY` and `BRAVE_API_KEY` work too.

**Automatic** tries what you have set up, in the order SearXNG, Brave Search, Exa. It uses Exa without an account only when nothing is set up, so searches meant for your own server do not go to a company.

## Privacy and safety

- The search service sees what the agent searches for, and websites see your IP address when it reads them.
- A web page can contain text that tries to give the agent orders. The agent is told not to follow it, and text that is hidden on the page is mostly left out, but this is no complete protection. Look at what it does after reading pages you do not trust.
- `web_fetch` does not open your own computer or network, such as `localhost` or your router. To allow a host, add it in the settings under **Hosts in your own network**.

## Settings file

Everything except the keys is in `~/.tausharp/agent/web-access.json`:

```json
{
  "search": "automatic",
  "searxngUrl": "http://localhost:8080",
  "allowedHosts": ["localhost"]
}
```

`search` is `automatic`, `exa`, `brave` or `searxng`.

## License

Apache-2.0. The design follows [pi-web-access](https://www.npmjs.com/package/pi-web-access) by Nico Bailon (MIT). Pages are read with [SmartReader](https://github.com/strumenta/SmartReader), [AngleSharp](https://github.com/AngleSharp/AngleSharp) and [PdfPig](https://github.com/UglyToad/PdfPig).
