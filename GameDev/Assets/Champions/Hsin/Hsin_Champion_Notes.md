# Hsin — chỉ số và kỹ năng

## Chỉ số hiện tại

Nguồn: `Data/Hsin-config.json`, được gán cho `PlayerEntity` trên prefab `Hsin.prefab`.

| Chỉ số | Giá trị |
| --- | ---: |
| Máu tối đa | 1890 |
| AD | 243 |
| AP | 0 |
| Giáp | 23 |
| Kháng phép | 15 |
| Tốc độ di chuyển | 6 |
| Tốc độ đánh | 1.0 |
| Tầm đánh | 2.5 m |
| Tốc độ đi bộ | 1.5 |
| Tốc độ chạy nhanh | 8 |

## Đòn đánh thường

- Attack 1–4 gây sát thương vật lý bằng 100% AD: `round(243 × 1.00) = 243` sát thương gốc mỗi đòn.
- Jump-Attack gây sát thương vật lý bằng 115% AD: `round(243 × 1.15) = 279` sát thương gốc.
- Attack 1–2 quét hình nón phía trước; Attack 3 đánh quanh Hsin; Attack 4 đánh vùng chữ nhật phía trước. Jump-Attack gây sát thương khi đáp xuống.

## Kỹ năng

### Q — Hóa Hsin-Fox

- Biến Hsin thành dạng Hsin-Fox tối đa 9 giây; có thể bấm Q lần nữa để trở về dạng người sớm.
- Hồi chiêu 24 giây, bắt đầu tính sau khi Hsin trở về dạng người.
- Không gây sát thương trực tiếp và không thể đánh khi đang ở dạng cáo.
- Khi bắt đầu biến hình, Hsin được đặt trạng thái bất tử. Các hệ thống khóa mục tiêu và gây sát thương dùng `CanBeTargetedBy` có kiểm tra bất tử sẽ bỏ qua Hsin cho đến khi trở về dạng người.
- Khi vào và thoát dạng cáo, Hsin nhảy/lướt nhẹ về phía trước.

### E — Nhảy lùi và bắn 5 đường đạn

- Bắn 5 đường đạn; mỗi đường gây sát thương vật lý bằng 35% AD.
- Với AD 243: `round(243 × 0.35) = 85` sát thương gốc mỗi đường; tối đa `5 × 85 = 425` sát thương gốc nếu cả 5 trúng cùng một mục tiêu.
- Tầm chọn mục tiêu 10 m; hồi chiêu 7 giây. Hsin nhảy lùi khoảng 5.5 m trong 0.45 giây.

### R — Đạn phép diện rộng và làm choáng

- Gây sát thương phép bằng 225% AD cho các mục tiêu địch trong bán kính 1.5 m tại điểm trúng.
- Với AD 243: `round(243 × 2.25) = 547` sát thương phép gốc cho mỗi mục tiêu trúng chiêu.
- Làm choáng 1.25 giây; tầm 12 m; hồi chiêu 35 giây.

## Giảm sát thương theo kháng của mục tiêu

Các con số trên là sát thương gốc trước kháng. Sát thương vật lý bị giảm bởi giáp; sát thương phép bị giảm bởi kháng phép. Với kháng từ 0 trở lên, sát thương thực nhận là `sát thương gốc × 100 / (100 + kháng)`. Kết quả được làm tròn thành số nguyên.
