# API khuyến mãi cho giao diện W2

Inject các interface trong `AbpDemo.Promotions` và `AbpDemo.Sales` vào component Blazor. Các phương thức dưới đây trả về DTO từ `AbpDemo.Application.Contracts`.

| Interface | Phương thức | Cách gọi |
| --- | --- | --- |
| `IPromotionAppService` | `GetListAsync`, `GetAsync`, `GetNewAsync` | Dùng `PromotionListInput` để phân trang, tìm theo mã/tên và lọc theo loại, trạng thái. Mở chi tiết, hoặc lấy `PromotionDto` mặc định cho form mới. |
| `IPromotionAppService` | `CreateAsync`, `UpdateAsync`, `GetDuplicateAsync`, `CompleteAsync`, `CancelAsync`, `DeleteAsync` | Gửi một `SavePromotionDto` gồm thông tin chung, cây luật, các mức, hàng tặng và mã ID CTKM loại trừ. Gửi lại `ConcurrencyStamp` của lần tải hoặc lưu gần nhất khi sửa, hoàn tất, hủy hoặc xóa. Lưu bản nháp nhân bản qua `CreateAsync` sau khi nhập mã mới. |
| `IPromotionAppService` | `ValidateRuleAsync` | Gửi loại CTKM và JSON. Gắn từng lỗi vào nút theo `Path` như `$.root.children[0]`. |
| `IPromotionAppService` | `GetPresetsAsync`, `CreatePresetAsync`, `DeletePresetAsync` | Đọc mẫu dùng chung và mẫu riêng của người đăng nhập. Khi áp dụng mẫu, chép `RuleTreeJson` vào form và xác nhận nếu khác loại. |
| `IPromotionAppService` | `GetCommentsAsync`, `AddCommentAsync`, `GetHistoryAsync` | Dùng ID CTKM đã lưu. DTO trả về thời điểm và người thực hiện nếu có. |
| `IPromotionLookupAppService` | `GetDimensionsAsync`, `GetDimensionValuesAsync` | Tải lại chiều khi đổi loại và đặt lại `ApplyFor` thành `C` cho loại D hoặc `P` cho loại L/G. Giá trị trả về mã và tên, kèm `ParentId` để dựng cây. Tìm theo mã hoặc tên. Với ngày và giờ, dựng bộ chọn ở UI và lưu mã theo định dạng trong SPEC. |
| `IPromotionLookupAppService` | `GetProductsAsync`, `GetUnitsAsync`, `GetWarehousesAsync`, `GetLocationsAsync`, `GetBudgetsAsync`, `GetExclusionsAsync`, `GetCustomersAsync`, `GetCustomerLocationsAsync` | Tải ĐVT/kho theo sản phẩm, vị trí theo kho hoặc khách hàng, ngân sách theo `PromoBy` và ngày bắt đầu. Gọi `GetUnitsAsync()` để lấy mã `BASE` và các mã ĐVT dùng trong cây luật. |
| `ISalesOrderAppService` | `SimulateAsync`, `CreateAsync` | Gửi `SalesOrderInput` với khách hàng, ngày và dòng hàng. Mặc định đơn giá bằng giá cơ sở × hệ số ĐVT. Bỏ trống `UnitPrice` để lấy giá mặc định, hoặc gửi giá người dùng đã sửa. `SimulateAsync` trả kết quả và giải thích theo ngôn ngữ hiện hành. `IncludeOpen` áp dụng khi tính thử. Lưu đơn luôn tính lại theo CTKM đã hoàn tất. |
| `ISalesOrderAppService` | `GetListAsync`, `GetAsync`, `CancelAsync` | Tìm theo số đơn hoặc tên/mã khách hàng. `SalesOrderDetailDto` có dòng hàng, chiết khấu và nhật ký. Hủy đơn hoàn lại phần ngân sách và tồn hàng tặng đã sử dụng. |

- `PromotionRules.DefaultJson` là cây trống cho CTKM không có điều kiện. Khi bật ngày kết thúc, UI điền ngày bắt đầu cộng một ngày. Giá trị gợi ý trong form mới là ngày bắt đầu cộng 30 ngày.
- Khóa nội dung khi `Status` khác `Open`. `DocStatus` lần lượt là 0, 1 và 2 cho mở, hoàn tất và đã hủy.
- Quyền `AbpDemo.Promotions` cấp quyền xem form và dữ liệu tra cứu. Các thao tác ghi và tính thử dùng quyền con tương ứng trong `AbpDemoPermissions.Promotions`. Đơn đã lưu dùng nhóm `AbpDemo.SalesOrders` với quyền con `Create` hoặc `Cancel`.
- Dùng các khóa `Enum:{TênEnum}.{GiáTrị}`, `Operator:{Mã}`, `Rule:{Loại}`, `Reason:{Mã}` và `Dimension:{Mã}` từ `AbpDemoResource` khi cần hiển thị nhãn.
- Với mức theo số lượng, CTKM loại D dùng ĐVT của điều kiện sản phẩm đầu tiên trong cây để đếm mọi dòng. Loại L và G dùng ĐVT của điều kiện sản phẩm khớp đầu tiên cho từng dòng. Khi không có điều kiện sản phẩm tương ứng, dùng ĐVT cơ sở. Dòng thiếu ĐVT cần quy đổi không được tính vào số lượng.
- Với `PromoBy=P` và `BreakBy=Q`, số lượng chọn mức. Phần trăm giảm giá tính trên thành tiền sau khấu trừ của dòng (L), các dòng đủ điều kiện có ĐVT quy đổi (G), hoặc toàn đơn (D).
