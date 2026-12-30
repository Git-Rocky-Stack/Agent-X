# Known Issues

Current limitations of Agent-X, each checked against the source code of version 2.5.1. Problems
that have been fixed are recorded in the [CHANGELOG](../CHANGELOG.md), not here. Issues numbered
#2 to #9 in earlier versions of this page, which comments in the installer script and in two test
files still cite, were fixed in June 2026; the CHANGELOG has the details.

_Last reviewed: 2026-12-26._

---

## Installation and distribution

### SmartScreen may still ask about a new release
The installer of 2.5.1 is code-signed, so Windows names its publisher. SmartScreen also looks at
how often a file has been downloaded, so it can ask you to confirm while a release is new. See
[RELEASE-SIGNING.md](RELEASE-SIGNING.md) for how to check a download.

### No OFFLINE installer for 2.5.1
Only the SLIM installer is published, and it downloads the built-in model on first run. For a
computer without internet access, build the OFFLINE installer from source.

---

## AI models

### GPU offload of the built-in model needs the NVIDIA CUDA 12 Toolkit
Agent-X ships the CUDA 12 build of llama.cpp (the `LLamaSharp.Backend.Cuda12.Windows` package) but not
the CUDA runtime libraries it loads (`cudart64_12.dll` and `cublas64_12.dll`). The CUDA backend
is used only when the NVIDIA CUDA 12 Toolkit is installed (`CUDA_PATH` points at it). Without the
toolkit the built-in model runs on the CPU, whatever **Automatic GPU layers** or **GPU Layers**
says under Settings > AI Providers > Built-in model. AMD and Intel GPUs are not used by the
built-in model; Ollama decides its own GPU use.

### Speech-to-text uses one model, on the CPU
Audio import and voice input always use the Whisper base model, and the bundled Whisper runtime
runs on the CPU. There is no model choice, no setting to force the spoken language (it is
detected), and no speaker labels. OGG and WebM files decode only where Windows has a codec for
them. Nothing downloads the model on its own: install it with **Download** under
Speech-to-Text Model on the Model Manager page. Audio imported without it is marked Failed with
that reason and is queued again after the download.

### The built-in provider keeps its model choice for one session
With **Built-in model** as the Active Provider, Set Active on another `.gguf` file in the Model
Manager applies until Agent-X closes, because the configured file is also the embedding model. To
change the built-in model for good, set `localModelFileName` in `settings.json` while Agent-X is closed.

---

## Privacy

### Plugins are not sandboxed
A plugin runs inside Agent-X with your Windows account's rights. Loading it into its own
assembly context keeps its dependencies apart from the app's and lets it be unloaded, but it
does not limit what the plugin can read or where it can connect. The permissions a plugin's
manifest lists are informational: nothing asks you to approve them and nothing enforces them.
Install only plugins you trust.

### The Collaborative Sync key is stored in the database
The sync folder and the **Encryption Key** you enter on the Collaborative Sync page are saved in
the database (`user_settings` table) as plain JSON. They are protected at rest only when database
encryption is on, and every backup contains the database.

---

## Knowledge Vault and documents

### Scanned PDFs are not read
PDF text is read from the file's text layer. A scanned PDF without one, or a PDF whose fonts have
no Unicode mapping, is recorded as Failed with the reason; there is no OCR for PDFs (images are
read with Windows OCR). Legacy `.doc`, RTF, Excel, PowerPoint and EPUB files are not supported.

### Re-indexing needs the original file
The vault keeps a document's extracted text and the path to its file; the file itself is not
copied (pages saved by Web Import are the exception). Re-index reads the file again, so when the
file was moved or deleted the document is marked Failed with "Source file no longer exists".

### Annotations are not highlighted in the text
Annotations are made in the Knowledge Vault's Document Preview, one passage at a time, and are
saved in yellow (the color can be changed on the Annotations page). The passage text does not
show existing annotations; they are listed under Annotations below it.

### A new Passage Length applies to documents indexed from then on
Changing **Passage Length** or **Passage Overlap** (Settings > Knowledge Vault) does not touch
documents that are already indexed: they keep their old passages until you use Re-index on them.

### Script-built web pages may import with little text
When a fetched page is only a script shell, Web Import tries to render it in a headless Chromium
through Playwright. Agent-X does not install that browser, so where it is missing the page is
imported from the plain HTML, which can contain little or no article text.

---

## Encryption and moving data

### Database encryption is one-way and tied to this installation
Database encryption (Settings > Database Encryption) cannot be turned off once it is on. The key
is a random 256-bit key wrapped with Windows DPAPI for your account and kept in
`%LOCALAPPDATA%\AgentX\encryption.info.json`. The database inside a backup stays encrypted with
that key, so such a backup can be restored only by this installation under the same Windows
account. Keep `encryption.info.json` safe: without it the database cannot be opened.

### The vector index is rebuilt at every start when the database is encrypted
With an unencrypted database the HNSW vector index is saved next to it. With encryption on it is
kept in memory only (its files would hold the vectors unencrypted) and rebuilt from the database
each time Agent-X starts, which takes longer for large vaults.

### Secrets in settings.json belong to one Windows account
API keys, the web search key or SearXNG address, the local API token, OAuth client secrets and the
scheduled-backup password are encrypted in `settings.json` with DPAPI for the current Windows
user. Copied to another account or computer, they cannot be decrypted: Agent-X clears them, keeps
the original file as `settings.json.undecryptable-<time>`, and they must be entered again.

---

## Connectors and sync

### You supply the OAuth app for Google and Microsoft
Agent-X ships no OAuth client credentials. Connecting Gmail, Google Calendar or Outlook needs your
own client, entered under Credentials beside the account on the Calendar or Email page: a Google OAuth
client of type Desktop app (with the Gmail and Google Calendar APIs enabled and your account added
as a test user), or a Microsoft Entra app registration with the "Mobile and desktop applications"
platform. The Microsoft tenant (`common` by default) and the redirect addresses can only be
changed in `settings.json`, with Agent-X closed. The connectors only read, and only Google and
Microsoft are supported (no IMAP, CalDAV or Exchange Web Services).

### Collaborative Sync carries records, not files or messages
A sync package carries document records, Collections, tags, conversations, annotations and system
prompts. It does not carry document files, passages or embeddings, chat messages or settings. A
document arrives pending when its file exists at the same path on the receiving computer, where it
is then indexed again, and failed otherwise; a conversation arrives without its messages.

Which documents a Collection holds is not synced either. When the same item was changed on two computers, the last
change wins; there is no way to choose by hand. Every computer needs version 2.3.0 or
later: version 2.2.0 renames the packages it reads, so the other computers never see them.

### Deletions reach other computers with exceptions
Deleting a document, annotation or Collection deletes it on the other computers at their next sync,
but not everything follows:
- A conversation is deleted elsewhere only where the copy has no messages.
- After a backup is restored, the next sync deletes again what the other computers deleted since. To
  get a document back, import its file again after that sync.
- A document whose file was changed and read again on one computer stays there when another computer
  deletes it. Delete it where it was changed, and it goes everywhere.
- A computer that syncs only selected Collections keeps everything outside them that did not arrive by
  sync. It also keeps what arrived with version 2.5.1 or earlier.
- When a Collection is deleted on one computer while another adds a sub-collection to it, the
  sub-collection can end up in a different place on each.
- Every computer needs a version later than 2.5.1. Older ones ignore deletions, and what was deleted
  with an older version has to be deleted once more on the other computers.
- Encrypted packages written earlier stay in the sync folder. They can still hold the name, summary
  and annotations of a document deleted since, but not its full text.

### The Android companion works over USB or the emulator only
The desktop's local API listens on `http://localhost:9846` and serves plain HTTP. The Android app
reaches it through the emulator (`http://10.0.2.2:9846`) or over USB after
`adb reverse tcp:9846 tcp:9846`; it refuses plain HTTP to any other host, and Wi-Fi or remote
connections are not supported. The app only reads (document and conversation lists, search), and
there is no iOS version. See [MOBILE-TRANSPORT.md](MOBILE-TRANSPORT.md).

---

## Temporal Identity

### Belief tracking understands English phrasing only
Beliefs are taken only from sentences in your chat messages that contain "I think", "I believe" or
"I feel" followed by "that", and their positivity is scored with fixed English word lists, so
views stated in other languages are not recorded. Insights in AI replies are detected with
English marker words (or an exclamation mark). Topic lookups on the Past Self page ignore case
for the letters A to Z only.

### The writing style is two measurements
Past Self measures the length of your sentences and how formal they are, and Draft as Me writes by
those. Phrases, sentence patterns and pronouns are not learned yet.

### Reading time is recorded but not shown
Agent-X records how long a conversation stays open in AI Chat and a document stays open in the
Knowledge Vault preview. No page displays these times yet.

---

## Profiles
- Agent-X does not remember which profile was in use when it closed. The next start uses the one
  marked **Use this profile when Agent-X starts**, or none.
- A profile names a model, not a provider. When the active provider does not have that model, the
  model from Settings answers.
- The collections of a profile apply to Ask Your Files and Semantic Search. The Document lookup
  step of a workflow does not use them: it searches the one collection its own settings name, or
  the whole vault.
- With **Automatic routing** on, a reply that is routed to another provider uses that provider's
  model from Settings, not the model of the profile.

---

## Text that is not translated yet
The app's pages, dialogs, notifications and status texts are available in all six languages. A few
texts are still English whatever the language:
- the reason a document failed, a workflow run failed or a sync pass failed;
- the names and texts of the built-in system prompts and workflow templates;
- the labels inside exported files (for example "Exported from Agent-X on", "Sources:" and the
  headings of search result and collection exports);
- the installer;
- the Android companion app, which has no translations.

---

## Smaller gaps
- Only the latest answer in a conversation can be regenerated; for an earlier one, use Branch from
  here. Conversations cannot be renamed.
- The summary of a very long document reads at most 40 sections spread over its text (about 300
  pages with the default Context Window); the rest is left out.
- Ask Your Files and Semantic Search can be limited to one Collection or to the collections of the
  profile in use, not to another combination of Collections or to single documents.
- Workflows run only when you start them; there are no schedules or triggers.
- Web Import reads a feed once, when you import it, and takes up to 100 pages from a sitemap.
- The Weekly Digest covers a fixed seven-day window and is built only when you click Generate
  Digest.
- `storagePath` in `settings.json` does not move the data folder. The database, settings, logs and
  encryption key always stay in `%LOCALAPPDATA%\AgentX`, while models, Web Import pages, exports
  and the vector store follow `storagePath`, so a changed value would write the embeddings to a
  second `agentx.db` there. Settings shows the value as Data Location, read-only; leave it at the
  default.
- Changes to the `Rag` section of `appsettings.json` take effect only after a restart.

---

## Development and testing
- The WinUI pages are compiled in CI but not driven by automated UI tests. View models and
  services are unit-tested; `scripts/uia-nav-smoke.ps1` walks the navigation rail through UI
  Automation on a Windows desktop, and [a2-smoke-test-checklist.md](a2-smoke-test-checklist.md)
  is the manual keyboard checklist.
- CI runs the test suite with `--blame-hang-timeout 5m`, so a test host that does not exit after
  the tests finish is stopped with a dump instead of blocking the job.
