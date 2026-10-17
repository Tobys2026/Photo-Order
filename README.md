# Social Prep Tool (PhotoCrop)

A modern, high-performance **WinUI 3** desktop application for cropping, formatting, styling, and batch-exporting photos for social media platforms (Instagram, TikTok, Reels, Stories, X, and YouTube Shorts).

[![Framework](https://img.shields.io/badge/Framework-WinUI%203%20%2F%20Windows%20App%20SDK-0078D4)](https://learn.microsoft.com/en-us/windows/apps/winui/winui3/)
[![.NET](https://img.shields.io/badge/.NET-10.0-512BD4)](https://dotnet.microsoft.com/)
[![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)

---

## ✨ Features

- 📸 **Aspect Ratio Presets**: One-click aspect ratio conversion:
  - `1:1` Square (Feed)
  - `4:5` Portrait (Instagram Feed Standard)
  - `9:16` Vertical (Stories, Reels, Shorts, TikTok)
  - `16:9` Landscape (Wide / YouTube)
- 🎞️ **Seamless Panorama Carousel Slicing**:
  - Automatically slices wide panoramas and landscape images into multi-slide continuous carousels.
  - **Auto-Slide Calculation**: Intelligently computes the optimal slide count (`2` to `10` slides) based on the image's aspect ratio to minimize cropping.
  - **Interactive Drag-Panning**: Live drag-and-drop panning to precisely position slice cut lines.
  - **Live Swipe Preview Simulator**: Test seamless carousel swiping directly inside the app before publishing.
- 🎨 **Adaptive Background Styles**:
  - **Gaussian Blur**: Smooth, GPU-accelerated background blur with adjustable strength slider (`0` to `100`).
  - **Solid Colors**: Predefined curated social palettes or customizable hex color picker with alpha support.
- 🖼️ **Adjustable Border / Padding**: Add clean `0%` to `30%` border margins with automatic background fill.
- 📐 **Social Safe Zone Overlays**: Visual bounds guides to prevent platform UI elements (usernames, captions, like buttons) from covering critical subject areas.
- ⚡ **Multi-Core Parallel Export**: Multi-threaded export pipeline utilizing all available CPU cores for batch export.
- 📌 **Preset Library**: Save custom combinations of ratio, background style, blur strength, and padding as reusable presets.
- ⌨️ **Keyboard Shortcuts**:
  - `Delete`: Remove selected item from queue
  - `Ctrl + E`: Trigger batch export

---

## 🛠️ Tech Stack

- **UI Framework**: [WinUI 3 (Windows App SDK)](https://github.com/microsoft/WindowsAppSDK)
- **Runtime**: [.NET 10](https://dotnet.microsoft.com/) / C# 13
- **Rendering & Preview Engine**: [SkiaSharp](https://github.com/mono/SkiaSharp) for high-framerate hardware-accelerated preview rendering
- **Image Processing Pipeline**: [SixLabors ImageSharp 3.1.12](https://github.com/SixLabors/ImageSharp) for multi-threaded batch export
- **Architecture**: MVVM using [CommunityToolkit.Mvvm](https://learn.microsoft.com/en-us/dotnet/communitytoolkit/mvvm/)

---

## 📋 Prerequisites

- **Windows 10** (version 1809 or higher) or **Windows 11**
- **.NET 10.0 SDK** (or later)

---

## 🚀 Getting Started

### 1. Clone the Repository
```bash
git clone https://github.com/your-username/PhotoCrop.git
cd PhotoCrop
```

### 2. Build the Project
```bash
dotnet build
```

### 3. Run the Application
```bash
dotnet run
```

---

## 📦 Publishing a Release Build

To produce a self-contained, high-performance standalone executable:
```bash
dotnet publish -c Release -r win-x64 --self-contained true
```

The output `.exe` will be located in:
`bin\Release\net10.0-windows10.0.26100.0\win-x64\publish\`

---

## 📄 License

This project is licensed under the [MIT License](LICENSE).
