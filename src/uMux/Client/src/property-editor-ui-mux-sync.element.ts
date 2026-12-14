import { html, customElement, property, state } from '@umbraco-cms/backoffice/external/lit';
import type { UmbPropertyEditorUiElement } from '@umbraco-cms/backoffice/property-editor';
import { UmbLitElement } from '@umbraco-cms/backoffice/lit-element';
import { MuxValue } from './types/muxvalue';
import { client } from './api/client.gen';
import { AssetStatus, Umux } from './api';

@customElement('umux-property-editor-ui-mux-sync')
export class uMuxPropertyEditorUIMuxSyncElement extends UmbLitElement implements UmbPropertyEditorUiElement {
  @property() public set value(newValue: MuxValue | undefined | null) {
    const changed = this._value?.JobId !== newValue?.JobId || this._value?.MuxAssetId !== newValue?.MuxAssetId;
    this._value = newValue;
    if (changed) {
      this._resolved = null;
      this._status = null;
      this.#refresh();
    }
  }
  public get value(): MuxValue | undefined | null { return this._value; }
  @state() private _value: MuxValue | undefined | null = null;
  @state() private _status: AssetStatus | null = null;
  @state() private _statusLoading = false;

  @state() private _resolved: MuxValue | null = null;
  #timer?: number;
  #request?: AbortController;
  #delay = 5000;
  #deadline = 0;

  override connectedCallback() {
    super.connectedCallback();
    document.addEventListener('visibilitychange', this.#visibilityChanged);
    this.#refresh();
  }

  override disconnectedCallback() {
    document.removeEventListener('visibilitychange', this.#visibilityChanged);
    this.#stop();
    super.disconnectedCallback();
  }

  #stop() {
    window.clearTimeout(this.#timer);
    this.#request?.abort();
    this.#request = undefined;
    this._statusLoading = false;
  }

  #visibilityChanged = () => {
    if (document.hidden) this.#stop();
    else if (this.#shouldPoll()) void this.#fetchStatus();
  };

  #refresh = () => {
    this.#stop();
    this.#delay = 5000;
    this.#deadline = Date.now() + 15 * 60_000;
    void this.#fetchStatus();
  };

  #shouldPoll() {
    return this._status === null || this._status === AssetStatus.UNKNOWN || this._status === AssetStatus.PREPARING;
  }

  #fetchStatus = async () => {
    const assetId = this.value?.MuxAssetId;
    const jobId = this.value?.JobId;
    if ((!assetId && !jobId) || !this.isConnected || document.hidden || this.#request || Date.now() >= this.#deadline) return;
    const request = this.#request = new AbortController();
    this._statusLoading = true;
    try {
      if (jobId) {
        const { data, response } = await client.get<{ 200: { assetId: string; playbackUrl: string; failed: boolean } }>({
          security: [{ type: 'http', scheme: 'bearer' }],
          url: '/umbraco/umux/api/v1/sync/' + encodeURIComponent(jobId), signal: request.signal,
        });
        if (request.signal.aborted) return;
        if (response.status === 204) this._status = AssetStatus.PREPARING;
        else if (!data) this._status = AssetStatus.UNKNOWN;
        else if (data.failed) this._status = AssetStatus.ERRORED;
        else {
          this._resolved = { MuxAssetId: data.assetId, PlaybackId: data.playbackUrl };
          this._status = AssetStatus.READY;
        }
      } else {
        const { data } = await Umux.getStatus({ query: { assetId: assetId! }, signal: request.signal });
        if (!request.signal.aborted) this._status = data ?? AssetStatus.UNKNOWN;
      }
    } catch {
      if (!request.signal.aborted) this._status = AssetStatus.UNKNOWN;
    } finally {
      if (this.#request === request) {
        this.#request = undefined;
        this._statusLoading = false;
        if (this.#shouldPoll()) {
          this.#timer = window.setTimeout(this.#fetchStatus, this.#delay);
          this.#delay = Math.min(this.#delay * 2, 30_000);
        }
      }
    }
  }

  #assetStatusColor = (status: AssetStatus | null) => {
    switch (status) {
      case AssetStatus.PREPARING: return 'warning';
      case AssetStatus.ERRORED: return 'danger';
      case AssetStatus.READY: return 'positive';
      default: return 'default';
    }
  };

  #assetStatusLabel = (status: AssetStatus | null) => {
    switch (status) {
      case AssetStatus.PREPARING: return 'Preparing';
      case AssetStatus.ERRORED: return 'Errored';
      case AssetStatus.READY: return 'Ready';
      case AssetStatus.NOT_FOUND: return 'Not Found';
      default: return 'Unknown';
    }
  };

  override render() {
    const video = this._resolved ?? this.value;
    return video
      ? html`<uui-ref-node name=${video.MuxAssetId ?? 'No asset id'} detail=${video.PlaybackId ?? 'No playback URL'} readonly>
          <uui-icon slot="icon" name="icon-video"></uui-icon>
          ${this._statusLoading ? html`<uui-loader size="s" slot="tag"></uui-loader>` : html`<uui-tag size="s" slot="tag" color=${this.#assetStatusColor(this._status)} @click=${this.#refresh}>${this.#assetStatusLabel(this._status)}</uui-tag>`}
        </uui-ref-node>`
      : html`<uui-tag look="placeholder">No video uploaded to Mux</uui-tag>`;
  }
}

export default uMuxPropertyEditorUIMuxSyncElement;
declare global { interface HTMLElementTagNameMap { 'umux-property-editor-ui-mux-sync': uMuxPropertyEditorUIMuxSyncElement; } }
