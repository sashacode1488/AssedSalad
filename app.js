const previewData = {
  audio: {
    title: "BGM_MainTheme • AudioClip • 1.42 MB",
    badge: "WAV / MP3 / OGG → FSB5",
    desc: "Play embedded or .resource-streamed FMOD FSB5 audio directly, export to WAV or raw FSB5, and replace any AudioClip with WAV, MP3, or OGG—automatically repacked into a valid FSB5 container.",
    chips: ["▶ Play", "Export WAV...", "Replace Audio..."]
  },
  texture: {
    title: "FloorVinyl_512 • Texture2D • 512 × 512",
    badge: "RGBA32 / DXT5 / DXT1",
    desc: "Decode Texture2D assets (including Unity 2022.3 .resS streamed textures) to PNG, inspect dimensions & formats, and replace from PNG/JPG/BMP/TGA with selectable compression.",
    chips: ["Replace (PNG/JPG)...", "DXT5", "Export PNG..."]
  },
  gameobject: {
    title: "HouseBakedReady • GameObject • #66",
    badge: "3D Textured + FBX Export",
    desc: "Inspect components, jump across m_Externals, preview multi-part Static-Batched 3D meshes with perspective-correct UV texturing and optional lighting, or export a full .fbx.",
    chips: ["Apply", "Export FBX (.fbx)...", "Lighting"]
  },
  particle: {
    title: "ExplosionFX • ParticleSystem • Rate 10/s",
    badge: "Live UV Sheet & Burst Sim",
    desc: "Preview ParticleSystem emitters in 3D with TextureSheetAnimation slicing, EmissionModule bursts, gravity, lifetime fade, and automatic alpha keying for additive sheets.",
    chips: ["Pause / Resume", "Restart", "LMB Orbit / RMB Pan"]
  },
  tagmanager: {
    title: "TagManager #3 • TagManager • 352 B",
    badge: "Properties Tree + Array Editor",
    desc: "Edit primitive fields, add or remove dynamic Array elements (like tags) safely, jump along PPtr references, or import/export full JSON.",
    chips: ["Apply", "+ Add Item", "- Remove", "Jump to PPtr"]
  }
};

const tabData = {
  bundles: {
    heading: "Open .assets, level*, globalgamemanagers & .unity3d",
    body: "Drag and drop any Unity container—including LZ4/LZMA AssetBundles, extensionless scene files (level0, globalgamemanagers), and .assets files. Cross-file PPtr references (m_FileID != 0) resolve across sibling files with one click."
  },
  textures: {
    heading: "Decode & Replace Texture2D & Sprites",
    body: "Preview textures and cropped atlas sprites right in the workspace. Replace any Texture2D from PNG/JPG/BMP/TGA and choose RGBA32, DXT5, or DXT1 encoding without vertical flip issues."
  },
  schema: {
    heading: "MonoBehaviour TypeTree, JSON Round-Trip & Dynamic Arrays",
    body: "Loads Managed/*.dll via MonoCecil for MonoBehaviour schemas, exports or imports any asset as JSON, clones assets to new PathIDs, and safely resizes arrays in the Property Tree."
  },
  video: {
    heading: "VideoClip & Font Support",
    body: "Preview metadata and open embedded or .resource-streamed VideoClips (MP4, WebM, OGV) in your system player, export or replace TTF/OTF fonts, and batch-export all assets at once."
  }
};

document.querySelectorAll(".mock-row").forEach((btn) => {
  btn.addEventListener("click", () => {
    document.querySelectorAll(".mock-row").forEach((b) => b.classList.remove("active"));
    btn.classList.add("active");
    const item = previewData[btn.dataset.preview];
    if (!item) return;
    document.getElementById("mockTitle").textContent = item.title;
    document.getElementById("mockBadge").textContent = item.badge;
    document.getElementById("mockDesc").textContent = item.desc;
    const actions = document.getElementById("mockActions");
    actions.innerHTML = item.chips
      .map((label, i) => `<span class="chip${i === item.chips.length - 1 ? " accent" : ""}">${label}</span>`)
      .join("");
  });
});

const tabs = Array.from(document.querySelectorAll(".tab"));

function activateTab(tab) {
  tabs.forEach((t) => {
    t.classList.remove("active");
    t.setAttribute("aria-selected", "false");
    t.setAttribute("tabindex", "-1");
  });
  tab.classList.add("active");
  tab.setAttribute("aria-selected", "true");
  tab.setAttribute("tabindex", "0");
  const info = tabData[tab.dataset.tab];
  if (!info) return;
  document.getElementById("tabHeading").textContent = info.heading;
  document.getElementById("tabBody").textContent = info.body;
}

tabs.forEach((tab, idx) => {
  tab.setAttribute("tabindex", idx === 0 ? "0" : "-1");
  tab.addEventListener("click", () => activateTab(tab));
  tab.addEventListener("keydown", (e) => {
    let nextIdx = -1;
    if (e.key === "ArrowRight") nextIdx = (idx + 1) % tabs.length;
    else if (e.key === "ArrowLeft") nextIdx = (idx - 1 + tabs.length) % tabs.length;
    else if (e.key === "Home") nextIdx = 0;
    else if (e.key === "End") nextIdx = tabs.length - 1;
    if (nextIdx >= 0) {
      e.preventDefault();
      tabs[nextIdx].focus();
      activateTab(tabs[nextIdx]);
    }
  });
});

const themeToggle = document.getElementById("themeToggle");
function applyTheme(theme) {
  if (theme === "light") {
    document.documentElement.setAttribute("data-theme", "light");
    if (themeToggle) themeToggle.textContent = "Dark";
  } else {
    document.documentElement.removeAttribute("data-theme");
    if (themeToggle) themeToggle.textContent = "Light";
  }
}

try {
  const savedTheme = localStorage.getItem("assetsalad-theme");
  if (savedTheme === "light" || savedTheme === "dark") {
    applyTheme(savedTheme);
  }
} catch {
  // ignore storage errors
}

if (themeToggle) {
  themeToggle.addEventListener("click", () => {
    const isLight = document.documentElement.getAttribute("data-theme") === "light";
    const next = isLight ? "dark" : "light";
    applyTheme(next);
    try {
      localStorage.setItem("assetsalad-theme", next);
    } catch {
      // ignore storage errors
    }
  });
}

const copyBtn = document.getElementById("copyBtn");
if (copyBtn) {
  copyBtn.addEventListener("click", async () => {
    const text = document.getElementById("buildCmd")?.textContent ?? "";
    try {
      await navigator.clipboard.writeText(text);
      copyBtn.textContent = "Copied!";
      setTimeout(() => {
        copyBtn.textContent = "Copy Commands";
      }, 1800);
    } catch {
      copyBtn.textContent = "Copy manually";
    }
  });
}
