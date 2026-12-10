# Device Access Password & Protection

<div class="doc-meta-bar">
  <span><strong>Document ID:</strong> SYNX-DOC-TOOL-007</span>
  <span><strong>Menu Path:</strong> <code>Device → Device Security &amp; Password...</code></span>
  <span><strong>Applies To:</strong> Live <code>USB CDC</code> &amp; <code>Modbus TCP</code> Sessions</span>
</div>

SynaptiX IDE allows commissioning engineers and plant administrators to lock a physical **SynaptiX Controller** with a **Device Access Password** so unauthorized personnel cannot overwrite control logic, alter network settings, or read back project configurations from the hardware.

::: info Scope of Device Password Protection
The Device Access Password protects **live hardware access** over both `USB CDC` and `Modbus TCP` connections. Once enabled on a controller, any workstation attempting to connect (`F4`) must enter the matching password before engineering operations are unlocked.
:::

---

## 1. Opening Device Security Settings

1. Connect SynaptiX IDE to your target controller (`F4`) via `USB CDC` or `Modbus TCP`.
2. On the top main menu bar, navigate to **Device → Device Security & Password...**.
3. Check the status banner at the top of the **SynaptiX Security — Device Password** dialog:
   - **Green dot (`Encrypted connection is active`):** The controller session is ready for password configuration.
   - **Amber dot (`Encrypted connection is not active`):** Connect to a physical controller with an active secure session before configuring a device password.

![SynaptiX Security — Device Password Configuration Dialog](/images/synaptix_device_password_config.png)

---

## 2. Setting or Changing a Device Password

Use the left panel (**Set or Change Device Password**) to enable protection on an unlocked controller or update an existing password while already authenticated:

1. Enter the desired password in **New Password**.
2. Re-enter the exact same password in **Confirm Password**.
3. Click **Set / Update Password**.
4. Confirm the green feedback message (`Device password committed to hardware.`).

::: tip Validation Rules
- Both **New Password** and **Confirm Password** must be non-empty and match exactly; otherwise, SynaptiX IDE displays an inline error without modifying the controller.
:::

---

## 3. Unlocking a Password-Protected Controller (`F4`)

Whenever you connect (`F4`) to a controller that has an active Device Access Password:

1. SynaptiX IDE automatically opens the **SynaptiX Security — Device Access Password** (**Device Access Protection**) prompt.
2. Enter the device password and confirm to unlock the session.
3. Once verified, all online workflows—including **Atomic Deploy (`Ctrl+F5`)**, **Upload from Device (`F6`)**, **Live Watch (`Ctrl+7`)**, and **Live Debug (`F8`)**—operate normally for the duration of the connection.
4. Clicking **Cancel** aborts the connection cleanly without altering controller state.

![SynaptiX Security — PLC Access Password Prompt](/images/synaptix_plc_password_prompt.png)

---

## 4. Clearing (Removing) a Device Password

If a controller is being returned to an open test bench or decommissioned, use the right panel (**Clear Device Password**) while connected:

1. Open **Device → Device Security & Password...**.
2. Enter the active password in **Current Password**.
3. Click **Clear Password**.
4. Confirm the green status message (`Device password cleared.`). Subsequent connections (`F4`) will no longer prompt for a password.

---

## 5. Lockout & Troubleshooting Reference

| Message / Condition | Meaning & Recommended Action |
| :--- | :--- |
| **Temporary lockout (`LockedOut`)** | Repeated failed password attempts trigger a temporary hardware lockout. Wait for the lockout cooldown before retrying with the correct password. |
| **Firmware unsupported (`NotSupported`)** | The connected controller is running an older Phase 1 firmware image that does not support device password commands (`0x06`). Update the controller firmware to use device password protection. |
| **Forgotten device password** | For plant security, device passwords cannot be retrieved in plain text from the hardware. Always record commissioned passwords in your **FAT / SAT handover documentation**. |

---

## Related Documentation

- [6. Atomic Deploy (`Ctrl+F5`)](/workspaces/deploy-tab)
- [10-Minute First Project](/getting-started/quickstart-first-project)
- [Error Codes & Troubleshooting](/appendices/error-codes-and-troubleshooting)
