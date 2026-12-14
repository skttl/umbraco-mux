# uMux changelog

## [19.1.0](https://github.com/skttl/umbraco-mux/releases/tag/19.1.0) and [17.1.0](https://github.com/skttl/umbraco-mux/releases/tag/17.1.0) — 2026-12-14

Use 19.1.0 with Umbraco 19 and 17.1.0 with Umbraco 17. These changes do not apply to the Umbraco 18 package.

### Background video uploads

uMux queues video transfers when editors save content, media or members. They can leave the editor while Mux processes the video. Once it is ready, uMux saves `MuxAssetId` and `PlaybackId` automatically.

**Upgrade note**  Code that reads the sync property immediately after saving must handle missing playback data on a first upload and previous playback data during a replacement. The worker saves the item again, which can trigger save notifications and create a draft. It never publishes content.

### What changed

- The built-in uploader streams files and limits transfers to one at a time per application instance. Each worker needs access to the site's media storage.
- The queue persists in Umbraco's key-value store. Jobs retry transient failures and can resume status checks after a restart without uploading the file again.
- A SHA-256 comparison skips repeat uploads when a stored fingerprint matches. A late job cannot overwrite a newer video.
- The editor avoids duplicate status checks, pauses in hidden tabs and cancels requests when closed. Automatic polling stops after 15 minutes. Click the status to refresh or save the item again to retry a failed job.
- The uploader checks that the transfer succeeded and waits for Mux to assign the asset ID before checking processing status.

### Dependency updates

- **17.1.0** raises minimum versions for MailKit, MessagePack, Identity Core, OpenAPI and cryptography packages.
- **19.1.0** raises the minimum Microsoft.Bcl.Cryptography version to 10.0.16.

[Compare 19.0.0 to 19.1.0](https://github.com/skttl/umbraco-mux/compare/19.0.0...19.1.0) · [Compare 17.0.0 to 17.1.0](https://github.com/skttl/umbraco-mux/compare/17.0.0...17.1.0)

## Earlier releases

| Version | Date | Compatibility |
| --- | --- | --- |
| [19.0.0](https://github.com/skttl/umbraco-mux/releases/tag/19.0.0) | 2026-12-10 | Stable Umbraco 19 support on .NET 11 |
| [19.0.0-beta01](https://github.com/skttl/umbraco-mux/releases/tag/19.0.0-beta01) | 2026-11-12 | Preview for the Umbraco 19 release candidate |
| [18.0.0](https://github.com/skttl/umbraco-mux/releases/tag/18.0.0) | 2026-09-10 | Umbraco 18 |
| [17.0.0](https://github.com/skttl/umbraco-mux/tree/17.0.0) | 2025-12-23 | Stable Umbraco 17 support |
| [17.0.0-rc1](https://github.com/skttl/umbraco-mux/tree/17.0.0-rc1) | 2025-12-23 | Release candidate for Umbraco 17 |
