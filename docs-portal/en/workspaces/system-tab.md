# 1. System Workspace (`Ctrl+1`)

<div class="doc-meta-bar">
  <span><strong>Document ID:</strong> SYNX-DOC-WS-001</span>
  <span><strong>Workspace:</strong> Tab 1 &bull; Shortcut <code>Ctrl+1</code></span>
  <span><strong>Scope:</strong> System Configuration, Peripheral Busses &amp; Device Connectivity Management</span>
  <span><strong>Standard:</strong> IEC/IEEE 82079-1 &bull; ANSI/ISA-101 &bull; IEC 61131-3</span>
</div>

---

## 1. Purpose & Operational Role

The **System Workspace** (`Ctrl+1`) is the system parameter administration, industrial communication bus provisioning, and device connection management center of SynaptiX IDE. Every target hardware device in the SynaptiX ecosystem—from distributed I/O modules (Remote I/O) and data acquisition loggers (Data Logger) to protocol conversion gateways (Gateway) and dedicated telemetry transfer units (DTU)—manages its peripheral communication contracts inside this workspace.

Across the engineering and commissioning lifecycle, the **System Workspace** governs four foundational operations:

1. **Transport Selection & Link Lifecycle (`F4`):** Seamlessly switching between direct serial commissioning (USB CDC), networked industrial Ethernet or Wi-Fi (Modbus TCP), and the built-in cycle-accurate virtual target (`SIMULATOR (VIRTUAL)`), backed by automatic link-loss recovery.
2. **Hardware Capability Discovery (`HardwareCapabilities`):** Interrogating the connected controller or target preset to discover its device class (`DeviceClass`), physical I/O variant (`DeviceVariant`), firmware version, and resource capacities. The IDE automatically provisions or conceals the corresponding peripheral sections, guaranteeing that the interface reflects the hardware ground truth 1:1.
3. **Unified 3-Column Peripheral & IoT Configuration:** Providing an ergonomic, structured interface to configure 6 peripheral subsystems: **RS-485 Modbus**, **Wi-Fi**, **MQTT Cloud Uplink**, **HTTP REST Client**, **Raw TCP Socket**, and **Zigbee Wireless Mesh**.
4. **Real-Time Frame Telemetry (Live Wire Frame Inspector):** Embedding an integrated protocol sniffer and decoder that parses raw Hex byte streams, Function Codes, CRC checksum verifications, and round-trip communication latencies directly from the target hardware, eliminating the need for external oscilloscopes or logic analyzers during cabinet commissioning.

::: tip ZERO-CONFIG FALLBACK FOR DEVICES WITHOUT PERIPHERAL BUSSES
For hardware devices that do not feature communication peripherals (such as baseline digital/analog Remote I/O units without networking chips), Tab 1 (**System**) automatically hides itself from the top navigation tab bar (`HasSystemTab == false`). In this case, SynaptiX IDE opens directly into Tab 2 (**Logic Graph**, `Ctrl+2`) so engineers can immediately start authoring FBD logic.
:::

---

## 2. Visual Layout & 3-Column Architecture

The main canvas of the **System Workspace** is engineered according to the ANSI/ISA-101 industrial HMI standard, organizing configuration workflows logically from left to right:

![SynaptiX IDE System Workspace](/images/synaptix_system_workspace.png)

### 3-Column Workspace Partitioning

| Region | Width / Position | Core Components | Operational Role |
| :--- | :--- | :--- | :--- |
| **Column 1: Subsystems Nav** | `220px` &bull; Left | 6 peripheral subsystem selectors with readiness badges & **Save Configuration** | Enables instant switching between communication channels (`RS-485`, `Wi-Fi`, `MQTT`, `HTTP`, `TCP`, `Zigbee`). Automatically filters sections based on the hardware profile. |
| **Column 2: Parameter Forms** | Flexible &bull; Center | Port settings, baud rates, polling register tables, IP addresses, and certificates | Provides structured, type-safe editors with built-in Bad-Data Defense, Master/Slave role toggles, and data scaling rules. |
| **Column 3: Live Context Inspector** | `340px` &bull; Right | Live Hex frame inspector, terminal pinout diagrams, and bus load metrics | Displays real-time TX/RX communication packets, CRC error counters, monthly data volume estimations, and terminal resistor wiring guides. |

---

## 3. The 6 Peripheral Communication Subsystems

Depending on the target device's hardware capabilities, the System Workspace provides dedicated parameter suites:

```mermaid
flowchart LR
    subgraph Target["Target Hardware Device"]
        direction TB
        HW["SynaptiX Target<br/>(Remote IO / Gateway / DTU)"]
    end

    subgraph Subsystems["6 Peripheral Subsystems in System Workspace"]
        direction TB
        S1["01. RS-485 Modbus<br/>Master / Slave / Passthrough"]
        S2["02. Wi-Fi Network<br/>Station / SoftAP / Static IP"]
        S3["03. MQTT Cloud Uplink<br/>AWS IoT / EMQX / TLS mTLS"]
        S4["04. HTTP REST Client<br/>POST / PUT Webhook Uplink"]
        S5["05. Raw TCP Socket<br/>Industrial Client Socket"]
        S6["06. Zigbee Wireless Mesh<br/>Coordinator / Router / Leaves"]
    end

    HW --> S1
    HW --> S2
    HW --> S3
    HW --> S4
    HW --> S5
    HW --> S6
```

### 3.1. Subsystem `01. RS-485 Modbus`
- **Modbus Master Mode:** Cyclic polling of third-party power meters, VFDs, and sensors (`Slave ID 1..247`, Read `FC01..FC04`, Write `FC05..FC16`, data types `INT16`, `UINT16`, `INT32`, `REAL/Float32`, `BOOL`, endianness `ABCD`, `CDAB`, `BADC`, `DCBA`).
- **Modbus Slave Mode:** Exposes local runtime memory to supervisory SCADA/HMI systems adhering to the [Standard Modbus SCADA Slave Register Map](/tools/rs485-and-scada-slave).
- **Transparent Passthrough Mode:** Ingests unformatted ASCII or raw binary streams (e.g. scales, barcode scanners) using silent interval frame delimiters (`FrameTimeoutDelayMs`, default `20 ms`).

### 3.2. Subsystem `02. Wi-Fi Network`
- 2.4 GHz industrial wireless band support.
- Configurable between **Station (STA)** mode (joining the factory plant WLAN) and **SoftAP** mode (for local maintenance without extra routers).
- Supports both **DHCP** auto-assignment and **Static IPv4** (`IP Address`, `Subnet Mask`, `Gateway`, `Primary/Secondary DNS`).
- Live Wi-Fi site survey with signal strength readouts (`dBm`) and hardware MAC address inspection.

### 3.3. Subsystem `03. MQTT Cloud Uplink`
- Secure ingestion to cloud brokers (AWS IoT Core, ThingsBoard, EMQX, HiveMQ, Azure IoT).
- Standard port `1883` (unencrypted) and encrypted port `8883` with Root CA verification and mutual TLS (`mTLS`).
- Granular Publish Topic, Subscribe Topic, Quality of Service (`QoS 0/1/2`), and `Retain` flag controls.
- **Last Will and Testament (LWT)** message definition for deterministic disconnect alerting.

### 3.4. Subsystem `04. HTTP REST Client`
- Direct payload uplinks to enterprise Web APIs and MES/ERP endpoints.
- Supports standard `POST` and `PUT` methods conforming to RFC 9110.
- Custom HTTP headers (e.g., `Authorization: Bearer <token>`, `Content-Type: application/json`).
- Trigger options: Periodic cyclic transmission or Instantaneous on value change (`OnDataChanged`).

### 3.5. Subsystem `05. Raw TCP Socket`
- Native TCP/IP client socket streams to in-plant industrial servers or data concentrators.
- Automated cyclic Heartbeat Ping packets keeping cellular 4G/LTE NAT sessions alive.
- Configurable reconnect timeouts and connection failure fallback strategies.

### 3.6. Subsystem `06. Zigbee Wireless Mesh`
- Integrates an onboard **Zigbee Coordinator** node for self-healing wireless sensor networks.
- Visual topology tree tracking mesh Routers and battery-powered End-Device leaves.
- Ingests wireless environmental sensors (temperature, pressure, vibration) directly into the [Tag Catalog](/workspaces/tag-catalog-tab).

---

## 4. Top Quick-Connect Bar & Device Administration Actions

### 4.1. Top Quick-Connect Bar
Positioned directly beneath the primary menu bar for zero-friction access:
- **Transport Switch:** Segmented toggle between `USB CDC` (serial cable) and `Modbus TCP` (Ethernet/network).
- **Target Port Selector:** Enumerates active COM ports, `SIMULATOR (VIRTUAL)`, or IP `Host : Port` endpoints.
- **Connect / Disconnect Button (`F4`):** Initiates or terminates the communication session.
- **Deterministic Status Pill:** Reflects ISA-101 semantic states: `Disconnected` (Gray), `Connecting` (Amber), `Connected` (Emerald Green), `Reconnecting` (Blinking Yellow), `Restarting` (Blue).

### 4.2. Core Device Management Actions (Device Menu)
- **Upload from Device (`F6`):** Reads the active logic graph, rule matrix, RS-485 scan table, and network parameters from MCU Flash into the IDE.
- **Atomic Deploy (`Ctrl+F5`):** Compiles and burns system configuration alongside control logic in a failsafe 2-phase atomic commit.
- **Sync Clock:** Synchronizes UTC epoch timestamps and timezone offsets to the hardware battery-backed RTC IC (or `SysTick` clock).
- **Soft Reboot:** Issues a software restart command without cutting cabinet power.
- **Factory Reset:** Clears non-volatile Flash memory back to out-of-the-box defaults (guarded by a safety confirmation modal).

---

## 5. Step-by-Step Commissioning Procedure

```mermaid
sequenceDiagram
    autonumber
    actor Engineer as Commissioning Engineer
    participant IDE as SynaptiX IDE (System Tab)
    participant Target as Target Hardware MCU

    Engineer->>IDE: Attach cable, select USB CDC / TCP and press F4
    IDE->>Target: Initial Handshake (Read Hardware Capabilities)
    Target-->>IDE: Return DeviceClass, Variant, FW Version, Peripheral Flags
    IDE->>IDE: Transition to Connected, expose matching subsystems
    Engineer->>IDE: Configure RS-485 / Wi-Fi / MQTT parameters
    Engineer->>IDE: Click Save Configuration & press Ctrl+F5 (Deploy)
    IDE->>Target: 2-Phase Atomic Deploy to Flash ROM
    Target-->>IDE: Acknowledge valid checksum & engage execution
```

1. Press `Ctrl+1` to activate the **System Workspace**.
2. In the **Top Quick-Connect Bar**, choose the communication port (`COMx` or IP endpoint) and press `F4`.
3. Verify that the connection indicator transitions to `Connected` (green) and observe the enabled peripheral sections in the left sidebar.
4. Select the desired subsystem (e.g., `RS-485 Modbus`), enter baud rates and polling register entries.
5. Inspect the **Live Wire Frame Inspector** in the right column to verify active TX/RX packet frames (CRC OK, low latency).
6. Click **Save Configuration**, then press `Ctrl+F5` to flash the system parameters directly to target hardware.

---

## 6. Engineering Best Practices & Operational Safety

::: warning AVOID CHANGING NETWORK OR BAUDRATE SETTINGS DURING ACTIVE PRODUCTION
Modifying UART baud rates or transitioning between Static IP and DHCP temporarily interrupts the communication link. Only commit network parameter modifications during planned maintenance windows or when machines are in Safe Stop.
:::

- **Verify RS-485 Bus Termination (120 $\Omega$):** Ensure that the 120 $\Omega$ termination resistor switch is enabled ONLY at the two physical endpoints of the trunk line, and disabled on intermediate slave drops, preventing destructive signal reflections.
- **Always Upload First (`F6`):** When servicing an operational controller in an existing cabinet, always press `F6` (**Upload from Device**) to create an offline backup before altering configuration parameters.
- **Enforce Mutual TLS on Public Networks:** For devices communicating over the Internet or cellular modems, always enforce port `8883` with verified CA certificates and private keys to protect industrial telemetry from snooping or spoofing.

---

## Related Documentation

- [Ecosystem & Hardware Presets Overview](/concepts/ecosystem-overview)
- [2. Logic Graph Canvas (`Ctrl+2`)](/workspaces/logic-graph-tab)
- [3. Tag Catalog (`Ctrl+3`)](/workspaces/tag-catalog-tab)
- [6. Atomic Deploy (`Ctrl+6`)](/workspaces/deploy-tab)
- [RS-485 Modbus & SCADA Slave Mapping](/tools/rs485-and-scada-slave)
- [MQTT TLS & Wi-Fi Configuration Guide](/tools/mqtt-and-wifi-config)
- [Dedicated DTU Hardware Guide](/tools/dtu-gateway-studio)
- [Zigbee Wireless Mesh Integration](/tools/zigbee-mesh-config)
