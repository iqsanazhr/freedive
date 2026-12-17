"use strict";

const { contextBridge, ipcRenderer } = require("electron");

contextBridge.exposeInMainWorld("freediveBridge", {
  onState: (cb) => ipcRenderer.on("freedive:state", (_ev, data) => cb(data)),
  onEvent: (cb) => ipcRenderer.on("freedive:event", (_ev, data) => cb(data)),
  onVoice: (cb) => ipcRenderer.on("freedive:voice", (_ev, data) => cb(data)),
  onCursor: (cb) => ipcRenderer.on("freedive:cursor", (_ev, pt) => cb(pt)),
  onBackdrop: (cb) => ipcRenderer.on("freedive:backdrop", (_ev, dataUrl) => cb(dataUrl)),
  onPopoverVisibility: (cb) => ipcRenderer.on("freedive:popover-vis", (_ev, vis) => cb(vis)),
  sendAction: (action, payload) => ipcRenderer.send("freedive:action", { action, ...(payload || {}) }),
  setOverlayInteractive: (interactive) => ipcRenderer.send("freedive:overlay-hit", Boolean(interactive)),
});
