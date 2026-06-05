# Isolate

A minimalist, ultra-high-fidelity desktop music application built for audiophiles who demand **Lossless Always** playback. 

**Isolate** strips away the clutter of modern streaming apps to focus on one thing: pristine, uncompromised sound. Drag in your raw audio, and let the app handle the rest with zero quality degradation.

---

## 🚀 Features

* **Lossless Always Architecture:** The audio engine never compresses, downgrades, or alters your music. A permanent, glowing `100% LOSSLESS` badge guarantees bit-perfect playback.
* **Instant WAV to FLAC Encoding:** Drag and drop uncompressed `.wav` files directly into the UI. The app seamlessly transcodes them to highly-optimized `.flac` files in the background and saves them to your local storage.
* **Premium Minimalist UI:** Designed using a modern high-contrast dark theme, featuring smooth gradients, fluid layouts, and rounded album art grids. No messy spreadsheets or endless columns—just your music.
* **Automatic Metadata Harvesting:** Extracts embedded metadata and high-resolution album artwork on the fly to dynamically skin your player interface.

---

## 🛠️ The Tech Stack

Isolate leverages a hybrid stack combining raw low-level audio processing speed with a modern hardware-accelerated user interface.

| Layer | Technology | Purpose |
| :--- | :--- | :--- |
| **User Interface** | Avalonia UI & XAML | Fluid, cross-platform UI rendering and custom dark-mode layouts. |
| **Backend Logic** | C# (.NET) | Drag-and-drop file processing, file management, and MVVM architecture. |
| **Audio Codec** | `Atma.libFLAC` | Compressing and reading the standard open-source FLAC format. |
| **Audio Engine** | `ManagedBass` (BASS Engine) | Delivering bit-perfect, low-latency audio directly to your soundcard. |
| **Metadata Parser**| `TagLibSharp` | Extracting track titles, artist info, and embedded artwork. |

---

## 📂 Project Structure

```text
Isolate/
├── src/
│   ├── ViewModels/       # C# Application logic & state management
│   ├── Views/            # XAML UI layouts (MainWindow.xaml, PlayerBar.xaml)
│   ├── Services/         # Core Audio Engine & FLAC Encoder services
│   └── Models/           # Track and Album data structures
└── Assets/               # App icons, fonts, and styling dictionaries
