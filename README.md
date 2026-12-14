# Archea (Optimized Unity Project)

2D Pixel-Art Action RPG với chế độ **Multiplayer Co-op (Host–Client, tối đa 4 người)**, xây dựng trên **Unity 6 (`6000.6.7f1`)** cùng Universal Render Pipeline (2D URP) và Netcode for GameObjects.

## Yêu cầu môi trường

- **Unity Editor**: `6000.6.7f1` (khuyến nghị mở qua Unity Hub).
- **Packages chính** (tự động khôi phục từ `Packages/manifest.json`):
  - `com.unity.render-pipelines.universal` (2D URP)
  - `com.unity.netcode.gameobjects` (Host–Client Multiplayer)
  - `com.unity.multiplayer.playmode` (Test 2–4 người chơi trên 1 máy)
  - `com.unity.inputsystem`, `com.unity.cinemachine`, `com.unity.2d.*`

## Cấu trúc dự án

- `Assets/Scenes/`: 16 scene chính trong Build Settings:
  - `World.unity` (Hub trung tâm & điểm khởi chạy)
  - `Ch1_M1` – `Ch5_M3` (15 màn chiến dịch trải dài 5 chương)
- `Assets/Scripts/`: Mã nguồn gameplay (Campaign, Classes, Combat, Items, LevelMechanics, Multiplayer, Profile, Skills, UI, VFX) và các công cụ tiện ích trong `Editor/`.
- `Assets/Resources/Archea/`: Dữ liệu ScriptableObject, cấu hình nhân vật, kỹ năng, VFX catalog.
- `Assets/Prefabs/`: Prefab mạng (`Network/`), quái vật (`Enemies/`), cơ chế màn chơi (`LevelMechanics/`), NPC và vật phẩm.
- `Assets/Art/` & `Assets/Animations/`: Tài nguyên đồ họa pixel art và hoạt ảnh đang được sử dụng trong game.
- `ProjectSettings/` & `Packages/`: Cấu hình Unity và danh sách gói phụ thuộc.

## Hướng dẫn chạy & test Multiplayer

1. Mở Unity Hub → **Add project from disk** → chọn thư mục `archea_optimize`.
2. Mở scene khởi đầu `Assets/Scenes/World.unity`.
3. Để test Co-op trên 1 máy:
   - Vào **Window → Multiplayer → Multiplayer Play Mode**.
   - Bật **Player 2** (hoặc thêm Player 3–4 nếu cần).
   - Nhấn **Play** để mở song song cửa sổ Host và Client.

## Build Windows (.exe)

- Mở **File → Build Profiles / Build Settings** (16 scene đã được cấu hình sẵn) hoặc dùng menu **Tools → Archea** từ `ArcheaBuildTool`.
- Thư mục đầu ra `Builds/` đã được loại trừ trong `.gitignore`.
