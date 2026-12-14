# VTC Asset Browser

Tìm và tải asset miễn phí (license CC0) ngay trong Unity, tự import và tạo Material URP.

| Nguồn | Có gì | Cách lấy |
|---|---|---|
| [Poly Haven](https://polyhaven.com) | Texture PBR, HDRI, model | Tìm và tải trong cửa sổ |
| [ambientCG](https://ambientcg.com) | Texture PBR, HDRI | Tìm và tải trong cửa sổ |
| [Kenney](https://kenney.nl/assets) | Sprite, UI, icon, âm thanh, model | Tải ZIP trên web rồi nhập bằng tool |

Tool chỉ chạy trong Editor, không thêm code vào bản build. Không cần tài khoản hay API key.

## Yêu cầu

- Unity 2022.3 trở lên.
- Project dùng URP. Built-in và HDRP chưa hỗ trợ.

## Cài đặt

- Project đã có VTC Orther: **VTC > Add Package > Asset Browser**.
- Project khác: **Package Manager > + > Install package from git URL**, dán
  `https://github.com/vtcong2299/VTC_AssetBrowser.git`.

## Sử dụng

1. Mở **VTC > Asset Browser**.
2. Chọn nguồn (Poly Haven, ambientCG) và loại (Texture, HDRI, Model).
3. Gõ từ khoá tiếng Anh rồi nhấn Enter, ví dụ `brick`, `wood`, `sunset`.
4. Bấm vào ảnh, chọn độ phân giải, bấm **Tải về**.
5. Dùng asset:
   - Texture: kéo Material vào object, hoặc chọn object rồi bấm **Gán cho object đang chọn**.
   - HDRI: bấm **Đặt làm Skybox**. Nên dùng 2K hoặc 4K, bản 1K làm nền trời bị mờ.
   - Model: kéo file FBX vào scene, Material đã gán sẵn.

### Kenney

Kenney không có API tải tự động. Chọn thẻ **Kenney**, mở trang web, tải file ZIP, rồi bấm **Nhập file ZIP**.
Bật **Ảnh là Sprite** cho bộ 2D/UI, bật thêm **Pixel art** để ảnh không bị mờ.

## Tool làm gì khi import

| Loại | Xử lý |
|---|---|
| Texture | Normal map dạng OpenGL, map dữ liệu tắt sRGB, ghép Metallic, AO, Smoothness vào một ảnh `_Mask.png` |
| HDRI | Cubemap và Material `Skybox/Cubemap` |
| Model | FBX, mỗi slot một Material. Vật liệu có alpha: tên chứa `glass` hoặc `lens` thì trong suốt, còn lại cắt alpha |

Map Displacement không được tải vì URP/Lit không cần. File gốc của Roughness, Metallic, AO không giữ lại sau khi ghép.

## File nằm ở đâu

```text
Assets/_AssetBrowser/
  PolyHaven/<id>/
  AmbientCg/<id>/
  Kenney/<tên bộ>/
  Credits.txt        tên, nguồn, tác giả, license, link của từng asset
```

Asset đã tải là file bình thường của project: gỡ tool vẫn dùng được. Tải lại cùng asset sẽ cập nhật Material cũ, không làm
đứt tham chiếu. Tải bản có độ phân giải khác thì texture và FBX của bản trước vẫn còn, tự xoá nếu không dùng.

Danh sách và ảnh xem trước được cache trong `Library/VtcAssetBrowser`.

## Lưu ý

- Mặc định 1K. 4K nặng cho git và mobile, chỉ dùng khi cần.
- Tool hỏi lại trước khi tải asset trên 100 MB. Một số cây của Poly Haven có FBX vài trăm MB.
- Poly Haven và ambientCG có thể đổi API; khi đó tool cần cập nhật, asset đã tải không bị ảnh hưởng.

Powered by [Poly Haven](https://polyhaven.com). Tool này không thuộc Poly Haven, ambientCG hay Kenney.
