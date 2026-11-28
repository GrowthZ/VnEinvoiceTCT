using System.IO;
using System.IO.Compression;
using System.Text;

namespace VnEinvoice.Integration.Tests;

/// <summary>
/// Trang tổng hợp theo đúng cấu trúc trang thật của dichvucong.gdt.gov.vn (đối chiếu 28/11/2026): kết quả htmx của "Tra cứu hồ sơ đã nộp trên DVC"
/// (bảng có cột trong comment, "Trang [input]/<span id=totalPage>" – "Tổng số bản ghi"), trang chi tiết hồ sơ với modal thông báo.
/// Dữ liệu là giả, không có thông tin doanh nghiệp thật.
/// </summary>
internal static class DvcFixtures
{
    public const string TaxCode = "0100000001";
    public const string ReturnId = "G00.00-261012-00000001";
    public const string ExtensionId = "G00.00-261012-00000002";
    public const string LaterId = "G00.00-261020-00000003";

    public static string LoginPage(string csrf) => $"""
        <!DOCTYPE html><html><head><meta name="csrf-token" content="{csrf}"/><meta name="csrf-header" content="X-XSRF-TOKEN"/></head>
        <body><form action="/tthc/login" method="post"><input type="hidden" name="_csrf" value="{csrf}"/></form></body></html>
        """;

    public static string HomePage(string csrf, string taxCode = TaxCode) => $"""
        <!DOCTYPE html><html><head><meta name="csrf-token" content="{csrf}"/></head><body>
        <span class="user-name"><span class="ten_dn">CÔNG TY KIỂM THỬ &amp; DỊCH VỤ</span></span>
        <span class="user-name dropdown-item" style="font-weight: 600;">MST tổ chức: {taxCode}</span>
        </body></html>
        """;

    public static string Row(int stt, string id, string procedure, string form, string period, string kind, int supplement, int count, string submitted, string status) => $"""
                        <tr>
                            <td class="align-middle text-center labelTableBody">{stt}</td>
                            <td class="align-middle text-center labelTableBody">
                                <i class="bi bi-eye" data-bs-title="Xem chi tiết" onclick="viewDetail(this)" data-ma-ho-so="{id}"></i>
                                    <form id="redirectForm" method="post" style="display:none;"><input name="_csrf" value="x" type="hidden"/></form>
                            </td>
                            <td class="align-middle labelTableBody">{id}</td>
                            <td class="text-start labelTableBody">
                                <a href="javascript:void(0);" onclick="viewDetail(this)" data-ma-ho-so="{id}"><span>{procedure}</span></a>
                            </td>
                            <!--doi voi to khai 02 GTGT thi hien thi them ma hso du an cho nguoi dung de chon-->
                            <td class="text-start labelTableBody">{form}</td>
                            <td class="align-middle labelTableBody">{period}</td>
                            <td class="align-middle labelTableBody">{kind}</td>
                            <td class="align-middle labelTableBody">{supplement}</td>
                            <td class="align-middle labelTableBody">{count}</td>
                            <td class="align-middle labelTableBody">00000 - Thuế cơ sở kiểm thử</td>
                            <td class="align-middle labelTableBody">{submitted}</td>
                            <td class="align-middle labelTableBody">
                                <span class="badge bg-success">{status}</span>
                                <br>
                            </td>
            <!--                <td class="align-middle labelTableBody">-->
            <!--                    <a class="link-opacity-50-hover" th:text="tchs.result.file">Xem tài liệu</a>-->
            <!--                </td>-->
                        </tr>
        """;

    public static readonly string ReturnRow = Row(1, ReturnId, "1.007022 - Khai thuế giá trị gia tăng đối với phương pháp trực tiếp trên doanh thu",
        "04/GTGT - TỜ KHAI THUẾ GIÁ TRỊ GIA TĂNG mẫu số 04/GTGT (TT80/2021)", "Q3/2026", "Chính thức", 0, 1, "12/10/2026 13:35", "Đã chấp nhận");
    public static readonly string ExtensionRow = Row(2, ExtensionId, "1.008590 - Gia hạn nộp thuế, khoản thu khác, tiền chậm nộp, tiền phạt",
        "GDNGHNT26 - VĂN BẢN ĐỀ NGHỊ GIA HẠN NỘP THUẾ VÀ TIỀN THUÊ ĐẤT", "12/10/2026", "Chính thức", 0, 1, "12/10/2026 13:44", "Đã chấp nhận");
    public static readonly string LaterRow = Row(11, LaterId, "1.007022 - Khai thuế giá trị gia tăng", "01/GTGT - TỜ KHAI THUẾ GIÁ TRỊ GIA TĂNG (TT80/2021)",
        "T09/2026", "Bổ sung", 1, 2, "20/10/2026 08:05", "Đã tiếp nhận");

    public static string SearchResult(int page, int totalPages, int totalRecords, string rows) => $"""
        <div>
            <div id="table-container">
                <section class="main-section mt-5 mb-4">
                    <div class="d-flex align-items-center justify-content-between mb-3">
            <div style="width: auto;">
                <div class="d-flex align-items-center gap-2"><span class="fw-bold">                          Trang                          <input
                        type="number" min="1" value="{page}"
                        class="form-control" id="gotoPageInput" style="width: 60px; display: inline-block;"
                        onchange="goToPage()" max="{totalPages}"/>                          /<span id="totalPage">{totalPages}</span> - Tổng số bản ghi: <span>{totalRecords}</span>                      </span></div>
            </div>
            <nav aria-label="Page navigation example"><ul class="pagination mb-0"><li class="page-item  active"><a class="page-link" onclick="onChangePage({page},10)">{page}</a></li></ul></nav>
        </div>
                        <div class="table-responsive">
                            <table class="table table-bordered table-hover">
                                <thead class="table-primary text-center">
                                <tr class="header">
                                    <th class="text-center align-middle" rowspan="2">STT</th><th>Thao tác</th><th>Mã hồ sơ</th><th>Tên TTHC</th><th>Tờ khai</th><th>Kỳ tính thuế</th>
                                    <th>Loại tờ khai</th><th>Lần nộp bổ sung</th><th>Lần nộp (Tờ khai)/File số (DLVC)</th><th>Cơ quan thuế tiếp nhận</th><th>Ngày nộp</th><th>Trạng thái</th><th>Hồ sơ đính kèm</th>
                                    <!--                            <th rowspan="2" class="text-center align-middle" th:text="qlhs.table.thong_bao"></th>-->
                                </tr>
                                </thead>
                                <tbody class="bg-white text-center">
        {rows}
                                </tbody>
                            </table>
                        </div>
                </section>
            </div>
            <script type="text/javascript">initTooltips('[data-bs-toggle="tooltip-thaotac"]')</script>
        </div>
        """;

    public const string EmptyResult = """
        <div>
            <div id="table-container">
                <section class="main-section mt-5 mb-4">
                    <div class="d-flex align-items-center justify-content-between mb-3">
                <div class="d-flex align-items-center gap-2"><span class="fw-bold">                          Trang                          <input
                        type="number" min="1" value="1"
                        class="form-control" id="gotoPageInput" onchange="goToPage()" max="0"/>                          /<span id="totalPage">0</span> - Tổng số bản ghi: <span>0</span>                      </span></div>
            </div>
                        <div class="text-center fw-bold">Không có dữ liệu</div>
                </section>
            </div>
        </div>
        """;

    public static string DetailPage(string csrf, string id, bool fromEtax = false, params (string Id, string Title, string Time)[] notices) => $"""
        <!DOCTYPE html><html><head><meta name="csrf-token" content="{csrf}"/></head><body>
        <script type="text/javascript">var token = "{csrf}";</script>
        <div class="row mb-3 align-items-start"><div class="col-md-2"><label class="col-form-label-sm fw-bold">Mã hồ sơ</label></div>
            <div class="col-md-4 d-flex align-items-center">
                <input class="form-control" readonly value="{id}" type="text">
                    <a class="link-opacity-50-hover bi bi-download ms-3"
                       href="#"
                       onclick="downloadHoSo(this); return false;"
                       style="width: 80px; font-size: small"
                       data-mahoso="{id}" data-is-thue-dien-tu="{(fromEtax ? "true" : "false")}">Tải xuống</a>
            </div>
        </div>
        <div class="modal fade" data-bs-backdrop="static" id="modalThongBao" role="dialog" tabindex="-1">
            <div class="modal-dialog modal-lg"><div class="modal-content" role="document">
                <div class="modal-header"><h1 class="modal-title fs-5">Xem thông báo</h1></div>
                <div class="modal-body row align-items-center">
        {string.Concat(notices.Select(n => $"""
                    <div class="row">
                        <div class="col-md-9 mb-3">
                            <div class="fw-bold">{n.Title}</div>
                            <div>{n.Time}</div>
                        </div>
                        <!-- Right Column: Download Button -->
                        <div class="col-md-3 text-md-end text-center mb-3">
                            <input id="csrfToken" value="{csrf}" type="hidden"/>
                            <a class="link-opacity-50-hover px-4 bi bi-download"
                               href="#"
                               onclick="downloadThongBao(this); return false;"
                               data-id="{n.Id}">Tải xuống</a>
                        </div>
                    </div>
        """))}
                </div>
                <div class="modal-footer" style="justify-content: center;"><button type="button">Đóng</button></div>
            </div></div>
        </div>
        </body></html>
        """;

    public static string ReturnXml(string taxCode) => $"""
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?><HSoThueDTu xmlns="http://kekhaithue.gdt.gov.vn/TKhaiThue"><HSoKhaiThue Id="ID-NODETOSIGN"><TTinChung>
        <TTinTKhaiThue><TKhaiThue><maTKhai>847</maTKhai><tenTKhai>TỜ KHAI THUẾ GIÁ TRỊ GIA TĂNG (Mẫu số 04/GTGT)</tenTKhai><loaiTKhai>C</loaiTKhai>
        <KyKKhaiThue><kieuKy>Q</kieuKy><kyKKhai>3/2026</kyKKhai></KyKKhaiThue></TKhaiThue>
        <NNT><mst>{taxCode}</mst><tenNNT>CÔNG TY KIỂM THỬ</tenNNT></NNT></TTinTKhaiThue></TTinChung></HSoKhaiThue></HSoThueDTu>
        """.Trim();

    public static string NoticeXml(string taxCode) => $"""
        <?xml version="1.0" encoding="UTF-8" standalone="no"?><TBaoThueDTu xmlns="http://kekhaithue.gdt.gov.vn/TBaoThue"><TBaoThue Id="_NODE_TO_SIGN"><TTinChung>
        <CQT><maCQT>00000</maCQT></CQT><NNhanTBaoThue><maNNhan>{taxCode}</maNNhan></NNhanTBaoThue>
        <TTinTBaoThue><maTBao>843</maTBao><tenTBao>V/v: Tiếp nhận hồ sơ thuế điện tử TT19</tenTBao></TTinTBaoThue></TTinChung></TBaoThue></TBaoThueDTu>
        """.Trim();

    /// <summary>Zip như nút "Tải xuống" hồ sơ trả về: files_{mã hồ sơ}_0.xml, …</summary>
    public static byte[] DossierZip(string id, params (string Name, string Content)[] files)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, content) in files.Length > 0 ? files : [($"files_{id}_0.xml", ReturnXml(TaxCode))])
            {
                using var stream = zip.CreateEntry(name).Open();
                stream.Write(Encoding.UTF8.GetBytes(content));
            }
        return buffer.ToArray();
    }

    public static byte[] EmptyZip()
    {
        using var buffer = new MemoryStream();
        using (new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true)) { }
        return buffer.ToArray();
    }

    public static string FileJson(string fileName, string fileType, byte[] content) =>
        System.Text.Json.JsonSerializer.Serialize(new { fileName, fileType, content = Convert.ToBase64String(content) });
}
