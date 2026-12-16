# HTTP_CLIENT — REST API & Webhook Dispatcher

<div class="doc-meta-bar">
  <span><strong>Document ID:</strong> SYNX-DOC-BLK-HTTP</span>
  <span><strong>Block Category:</strong> IIoT Cloud &amp; IP Network</span>
  <span><strong>Execution Class:</strong> Non-Blocking HTTP/HTTPS REST Client</span>
  <span><strong>Standard:</strong> IETF RFC 9110 HTTP Semantics &bull; JSON Webhook Telemetry</span>
</div>

## 1. Synopsis & Execution Semantics

The `HTTP_CLIENT` (**REST API & Webhook Client**) function block enables a SynaptiX edge controller to push structured JSON telemetry, production batch completions, or equipment fault alerts directly to enterprise ERP/MES endpoints, InfluxDB/Grafana webhooks, or custom REST APIs via `POST` or `PUT` requests without requiring an intermediate MQTT broker.

Execution guarantees:
- **Asynchronous Non-Blocking Socket Worker:** DNS lookup, TCP/TLS handshake, HTTP request serialization, and response header parsing execute on an isolated network task bounded by `TimeoutSec` (`1..30 s`). Network latency never delays the deterministic control scan cycle.
- **Live HTTP Status Inspection:** Captures the exact server response status code (`200`, `201`, `400`, `401`, `500`) on the `Status` (`StatusCode`) output pin so FBD logic can distinguish successful cloud ingestion (`2xx` → `Done` pulse) from authentication or server errors (`4xx`/`5xx` → `Err` flag).
- **Snapshot Configuration & JSON Validator:** The modal configuration dialog includes a live Visual Field Builder, placeholder injector, UTF-8 byte counter, and real-time `JsonDocument` syntax checker before deployment.

---

## 2. Pinout & Signal Contract

| Pin | Direction | Signal Kind | Data Type | Visibility | Functional Contract |
| :--- | :---: | :---: | :---: | :---: | :--- |
| `Trig` | Input | Event (`0 → 1`) | `BOOL` | Always visible | Request Trigger: Initiates an HTTP `POST`/`PUT` transaction on rising edge (`0 → 1`) when `TriggerMode = Event` (and allows manual override in `Cyclic` mode). |
| `Data` | Input | Value | `BOOL` / `INT32` / `REAL` | Always visible | Single-Wire Payload Input: Supplies the primary process value when `DataTag` is set to *FBD Canvas DATA Pin (Auto-link)* in `Raw` or single-value `Custom` mode. Multi-tag payloads bind via the Fields table in `JSON` mode. |
| `Busy` | Output | Value | `BOOL` | Always visible | Transaction In-Flight: Remains `1` from request dispatch until the server responds or `TimeoutSec` expires. |
| `Done` | Output | Event (Pulse) | `BOOL` | Always visible | 2xx Success Pulse: Emits a 1-scan pulse (`1`) when an HTTP `200..299` response is received. |
| `Err` (`Error`) | Output | Event / Flag | `BOOL` | Always visible | Fault Indicator: Asserts `1` on DNS/socket connection failure, request timeout, or HTTP `4xx`/`5xx` error status. |
| `Status` (`StatusCode`) | Output | Value | `INT32` | Always visible | HTTP Status Code: Outputs numeric HTTP response code (`200`, `201`, `401`, `404`, `500`, or `0` on transport timeout). |

---

## 3. Inspector Parameters & Constraints

Click `[ Configure HTTP Client... ]` (or double-click the node) to open the **REST Webhook Configuration Dialog**:

| Parameter | Property Key | Type & Domain | Default | Firmware Limit & Validation Contract |
| :--- | :--- | :--- | :---: | :--- |
| HTTP Method | `Method` | `"POST"` \| `"PUT"` | `"POST"` | `POST` for appending event/telemetry records; `PUT` for idempotent state updates. |
| Endpoint URL | `Url` | `String` (`<= 87 chars` ASCII) | `"http://api.myserver.com/telemetry"` | Must start with `http://` or `https://`, contain no spaces, and not exceed `87` chars (`BlockProtocolLimits.HttpUrlMaxChars = 87`, `+20..+63`). |
| Custom Headers | `CustomHeaders` | `String` (`<= 95 chars` ASCII) | `"Content-Type: application/json"` | Optional HTTP header lines (`<= 95 chars`, separated by `\n`), stored in `0x3900..0x3BFF` (`HttpHeadersMaxChars = 95`). |
| Request Timeout | `TimeoutSec` | `UINT16` (`1..60 s`) | `10` s *(60 s max)* | Maximum wait window (`1..60` seconds) before aborting an unresponsive socket and asserting `Err = 1`. |
| Trigger Mode | `TriggerMode` | `"Event"` \| `"Cyclic"` | `"Event"` | `Event`: transmits on `Trig` rising edge (`0 → 1`) · `Cyclic` (`Periodic`): transmits automatically on timer interval. |
| Cyclic Interval | `PeriodicIntervalSec` / `IntervalMs` | `UINT16` (`s` / `ms`) | `30` s (`5` s node) | Periodic dispatch interval when `TriggerMode = Cyclic`. |
| Payload Mode | `PayloadMode` | `"JSON"` \| `"Custom"` \| `"Raw"` | `"JSON"` | Selects JSON Visual Field Builder, Custom Template (`<= 512 bytes`), or Raw scalar value. |
| Custom Template | `CustomTemplate` | `String` (`<= 512 bytes`) | `{"device":"{device}","ts":{ts},"val":{val}}` | Active when `PayloadMode = Custom`. Shares the `512`-byte Outbound template buffer (`+64..+319`) and supports `` `{device}` ``, `` `{ts}` ``, `` `{val}` ``, `` `{tag}` ``, and `` `{unit}` ``. |

*(See [Payload Macros & Capacity Limits](/appendices/macro-tokens-and-limits) for firmware string budget optimization tips such as using concise reverse-proxy paths).*

---

## 4. Asynchronous HTTP Rules & Response Handshaking

The `HTTP_CLIENT` block dispatches outbound REST webhook requests in an asynchronous background worker:
- **Triggering:** Dispatched on rising edges of pin `Trig` or periodically via `CyclicIntervalSec`.
- **Busy Guard (`Busy = 1`):** Asserts `Busy = 1` throughout TCP connection setup and transmission.
- **Success Handshake (`Done = 1`):** When the remote endpoint replies with `HTTP 200..299`, pin `Done` pulses `1` for one scan cycle and updates `Status` (e.g. `200`).
- **Network Fault Handling (`Err = 1`):** If an HTTP `4xx / 5xx` error occurs or the connection times out (`TimeoutSec`), `Err` asserts and `Status` reflects the HTTP error code.
- **Status Pin Lowering (`CommunicationMacroLowering`):** Wiring `Busy` (`HttpBusyTagIndex`, `DtuRouting` `+4`), `Done` (`+5`), or `Err` (`+6`) to downstream `ACTION`, `GUARD`, or `TRIGGER` blocks automatically lowers into deterministic ECA rules.

---

## 5. Validation, Error Handling & Live Diagnostics

- **Strict Firmware String Length & Capacity Guards (Option A Unified Outbound):**
  - Each `HTTP_CLIENT` block shares the **16-slot Outbound pool (`0x2000..0x33FF`, `BlockKind = 1`)** with `MQTT_PUB` (`MQTT_PUB + HTTP_CLIENT <= 16` total), supporting up to **8 JSON fields** in the Visual Field Builder.
  - `Url` is capped at `<= 87 chars` ASCII (no spaces) and validated for `http://` or `https://` scheme prefix (`HasUrlError`), while `CustomHeaders` is capped at `<= 95 chars` (`0x3900..0x3BFF`, `HasHeadersError`). Both are enforced live in the UI and during **Deploy Preflight (`[DTU HTTP]`)**.
  - `CustomTemplate` shares the `512`-byte Outbound template buffer (`+64..+319`) and is checked live with `MqttPayloadLengthCalculator` and `JsonDocument.Parse` (`HasJsonError`) so missing quotes or commas are caught immediately inside the dialog.
- **Re-Entrancy Protection (`Busy = 1`):** Trigger edges arriving while `Busy = 1` are safely ignored so slow cloud endpoints cannot exhaust MCU socket descriptors.
- **Live Canvas Status Pill (`F8`):** Displays `READY`, `TX...` (in flight), `HTTP 200 (#14)` (last status code and cumulative request count), or `ERR: <Reason>`.

---

## 6. Practical Industrial Wiring Example

### MES Production Work-Order Completion Webhook (`CTU` → `HTTP_CLIENT` `POST`)

**Objective:** Every time a [`CTU`](/blocks/ctu) counter completes a `50`-part pallet (`Q` rising edge), send an HTTP `POST` JSON report containing part count (`CNT_PalletParts`) and line temperature (`VREG0_LineTemp`) to the plant MES server `http://192.168.10.25:8000/mes/batch`.

<div class="synx-node-chain">
  <div class="synx-canvas-node is-counter">
    <div class="synx-node-header">
      <div class="synx-node-header-left">
        <svg class="synx-node-icon" viewBox="0 0 16 16"><path d="M5.5,3 L5.5,13 M10.5,3 L10.5,13 M2,6.5 L14,6.5 M2,10 L14,10" /></svg>
        <span>CTU COUNTER</span>
      </div>
      <span class="synx-node-status is-active">● 50 / 50</span>
    </div>
    <div class="synx-node-body">
      <div class="synx-node-pin is-in" style="visibility: hidden;">● In</div>
      <div class="synx-node-content">
        <span class="synx-node-tag">PV = 50 • CV CNT_Parts</span>
        <span class="synx-node-alias">Pallet Finished</span>
        <span class="synx-node-val">Rising Pulse Q</span>
      </div>
      <div class="synx-node-pin is-out">Q ●</div>
    </div>
  </div>

  <div class="synx-node-wire">
    <div class="synx-wire-line"></div>
    <span class="synx-wire-badge is-bool">TRIG</span>
  </div>

  <div class="synx-canvas-node is-trigger">
    <div class="synx-node-header">
      <div class="synx-node-header-left">
        <svg class="synx-node-icon" viewBox="0 0 16 16"><path d="M2,5 L14,5 M14,5 L10,2 M14,5 L10,8 M14,11 L2,11 M2,11 L6,8 M2,11 L6,14" /></svg>
        <span>HTTP_CLIENT</span>
      </div>
      <span class="synx-node-status is-active">● POST JSON</span>
    </div>
    <div class="synx-node-body">
      <div class="synx-node-pin is-in">● Trig</div>
      <div class="synx-node-content">
        <span class="synx-node-tag">POST /mes/batch</span>
        <span class="synx-node-alias">MES Webhook</span>
        <span class="synx-node-val">Payload: Qty &amp; Temp C</span>
      </div>
      <div class="synx-node-pin is-out">Out ●</div>
    </div>
  </div>

  <div class="synx-node-wire">
    <div class="synx-wire-line"></div>
    <span class="synx-wire-badge">STATUS</span>
  </div>

  <div class="synx-canvas-node is-comparator">
    <div class="synx-node-header">
      <div class="synx-node-header-left">
        <svg class="synx-node-icon" viewBox="0 0 16 16"><path d="M3.5,6 L8,9 L3.5,12 M9.5,7 L13,7 M9.5,10.5 L13,10.5" /></svg>
        <span>COMPARATOR</span>
      </div>
      <span class="synx-node-status is-true">● 200 OK</span>
    </div>
    <div class="synx-node-body">
      <div class="synx-node-pin is-in">● In</div>
      <div class="synx-node-content">
        <span class="synx-node-tag">HTTP == 200</span>
        <span class="synx-node-alias">Verify Response</span>
        <span class="synx-node-val">Transaction Succeeded</span>
      </div>
      <div class="synx-node-pin is-out">Out ●</div>
    </div>
  </div>

  <div class="synx-node-wire">
    <div class="synx-wire-line"></div>
    <span class="synx-wire-badge is-bool">ENABLE</span>
  </div>

  <div class="synx-canvas-node is-action">
    <div class="synx-node-header">
      <div class="synx-node-header-left">
        <svg class="synx-node-icon" viewBox="0 0 16 16"><path d="M2,8 L4,8 M12,8 L14,8 M4,4.5 A3.5,3.5 0 1 1 4,11.5" /></svg>
        <span>ACTION</span>
      </div>
      <span class="synx-node-status is-pass">● CLEAR</span>
    </div>
    <div class="synx-node-body">
      <div class="synx-node-pin is-in">● In</div>
      <div class="synx-node-content">
        <span class="synx-node-tag">DO2 = 0</span>
        <span class="synx-node-alias">Clear Network Alarm</span>
        <span class="synx-node-val">Bus Health Healthy</span>
      </div>
      <div class="synx-node-pin is-out" style="visibility: hidden;">Out ●</div>
    </div>
  </div>
</div>

**Configuration Steps:**
1. Place `HTTP_CLIENT` on the canvas and open its configuration dialog:
   - `Method = "POST"`
   - `Url = "http://192.168.10.25:8000/mes/batch"` (`35` chars `<= 64`)
   - `CustomHeaders = "X-Api-Key: synx-mes-01"` (`22` chars `<= 56`)
   - `TimeoutSec = 5`, `TriggerMode = "Event"`, `PayloadMode = "JSON"`
2. In the Visual Field Builder, add two fields:
   - `qty` → `CNT_PalletParts` (`INT32`)
   - `temp_c` → `VREG0_LineTemp` (`REAL`)
3. Click **Apply**, wire `CTU.Q` to `HTTP_CLIENT.Trig`, and monitor `HTTP 200 (#1)` live during commissioning.