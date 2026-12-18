"use strict";

const { contextBridge, ipcRenderer } = require("electron");

contextBridge.exposeInMainWorld("spacediveBridge", {
  onState: (cb) => ipcRenderer.on("spacedive:state", (_ev, data) => cb(data)),
  onEvent: (cb) => ipcRenderer.on("spacedive:event", (_ev, data) => cb(data)),
  onVoice: (cb) => ipcRenderer.on("spacedive:voice", (_ev, data) => cb(data)),
  onCursor: (cb) => ipcRenderer.on("spacedive:cursor", (_ev, pt) => cb(pt)),
  onBackdrop: (cb) => ipcRenderer.on("spacedive:backdrop", (_ev, dataUrl) => cb(dataUrl)),
  onPopoverVisibility: (cb) => ipcRenderer.on("spacedive:popover-vis", (_ev, vis) => cb(vis)),
  sendAction: (action, payload) => ipcRenderer.send("spacedive:action", { action, ...(payload || {}) }),
  sendConfirmReply: (confirmId, approved) =>
    ipcRenderer.send("confirm-reply", { confirm_id: String(confirmId || ""), approved: Boolean(approved) }),
  setOverlayInteractive: (interactive, rect) =>
    ipcRenderer.send(
      "spacedive:overlay-hit",
      rect ? { interactive: Boolean(interactive), rect } : Boolean(interactive)
    ),
  invokeProviders: (op, payload) =>
    ipcRenderer.invoke("spacedive:providers-op", { op, ...(payload || {}) }),
});
