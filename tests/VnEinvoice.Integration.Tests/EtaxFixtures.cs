namespace VnEinvoice.Integration.Tests;

/// <summary>
/// Trang tổng hợp theo đúng cấu trúc trang thật của dichvucong/thuedientu (đối chiếu 28/11/2026): form dse_*, bảng có cột trong comment,
/// dòng phụ lục "n.1", phân trang "Trang x/<b>y</b>. Có <b>z</b> bản ghi". Dữ liệu là giả, không có thông tin doanh nghiệp thật.
/// </summary>
internal static class EtaxFixtures
{
    public const string TaxCode = "0100000001";
    public const string SessionId = "SyntheticSession01";
    public const string ProcessorId = "SYNTHETICPROCESSOR";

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

    public static string JumpPage => $"""
        <script type="text/javascript">
        window.location.href = '/etaxnnt/Request?&dse_sessionId={SessionId}&dse_applicationId=-1&dse_pageId=1&dse_operationName=corpJumpProc&dse_errorPage=error_page.jsp&dse_processorState=initial&dse_nextEventName=start&toOpName=ssoTTHC';
        </script>
        """;

    public static string AutoSubmit(string operation, string eventName, int pageId, string? overrideOperation = null) => $"""
        <!DOCTYPE html>
        <form name="" method="post" action="/etaxnnt/Request" id='mainForm'>
        <input type="hidden" name="dse_sessionId" value="{SessionId}" />
        <input type="hidden" name="dse_applicationId" value="-1" />
        <input type="hidden" name="dse_pageId" value="{pageId}" />
        <input type="hidden" name="dse_operationName" value="{operation}" />
        <input type="hidden" name="dse_errorPage" value="error_page.jsp" />
        <input type="hidden" name="dse_processorState" value="initial" />
        <input type="hidden" name="dse_nextEventName" value="{eventName}" />
        </form>
        <script type="text/JavaScript">
        {(overrideOperation == null ? "document.getElementById(\"mainForm\").submit();" : $"var mainForm = document.getElementById('mainForm');\n\tmainForm.dse_operationName.value = \"{overrideOperation}\";\n\tmainForm.submit();")}
        </script>
        """;

    /// <summary>Trang kiểm tra plugin ký số: nhiều window.location trong hàm, chuyển trang bằng goProc().</summary>
    public static string PluginCheckPage => $$"""
        <html><head><title>Thue dien tu</title>
        <script>function forceSubmit() { goProc('corpIndexProc', 'start'); }
        function fncNotInstalled(){ goProc('corpPluginProc'); //window.location.href = '/etaxnnt/Request?&dse_sessionId={{SessionId}}&dse_operationName=corpPluginProc';
        }</script></head><body>
        <form name="" method="post" action="/etaxnnt/Request" id='goProcForm'>
        <input type="hidden" name="dse_sessionId" value="{{SessionId}}" />
        <input type="hidden" name="dse_applicationId" value="-1" />
        <input type="hidden" name="dse_pageId" value="3" />
        <input type="hidden" name="dse_operationName" value="retailIndexProc" />
        <input type="hidden" name="dse_errorPage" value="error_page.jsp" />
        <input type="hidden" name="dse_processorState" value="initial" />
        <input type="hidden" name="dse_nextEventName" value="start" />
        </form>
        <form name="" method="post" action="/etaxnnt/Request" id='nextEventForm'>
        <input type="hidden" name="dse_sessionId" value="{{SessionId}}" />
        </form>
        {{new string(' ', 4000)}}
        </body></html>
        """;

    public static string Row(int stt, string id, string name, string period, string kind, int count, int supplement, string date, string status, bool hasFile = true) => $"""
        <tr>
            <td class="align-c" style="vertical-align:middle">
                {stt}
            </td>
            <td class="align-l" style="vertical-align:middle">
                {id}
            </td>
            <td class="align-l" style="vertical-align:middle">
                {(hasFile ? $"<a title=\"T&#7843;i t&#7879;p t&#7901; khai v&#7873;\" onclick=\"downloadTkhai('{id}');\">\n{name}\n</a>" : name)}
            </td>
            <td class="align-c" style="vertical-align:middle">
                {period}
            </td>
            <td class="align-c" style="vertical-align:middle">
                {kind}
            </td>
            <td class="align-c" style="vertical-align:middle">
                {count}
            </td>
            <td class="align-c" style="vertical-align:middle">
                {supplement}
            </td>
            <td class="align-c" style="vertical-align:middle">
                {date}
            </td>
            <td class="align-c" style="vertical-align:middle">
                <a href="#" title="Gửi phụ lục" onclick="gui_phu_luc('{id}');"><img src="/etaxnnt/static/images/upload.bmp" /></a>
            </td>
            <td class="align-l" style="vertical-align:middle">
                Thuế cơ sở kiểm thử
            </td>
            <td class="align-l" style="vertical-align:middle">
                {status}
            </td>
        <!--                                                                 <td class="align-c" style="vertical-align:middle"> -->
        <!--                                                                              <p>  -->
        <!--                                                                                  <font style="color:red;">Trạng thái</font>  -->
        <!--                                                                              </p>  -->
        <!--                                                                  </td>  -->
            <td class="align-c">
                <a href="#" onclick="thongBao('{id}'); return false;">
                    Thông báo
                </a>
            </td>
        </tr>
        """;

    public static string AttachmentRow(string stt, string id, string name, string date) => $"""
        <tr>
            <td class="align-c" style="vertical-align:middle">{stt}</td>
            <td class="align-c" style="vertical-align:middle"></td>
            <td class="align-l" style="vertical-align:middle"><a title="T&#7843;i t&#7879;p t&#7901; khai v&#7873;" onclick="downloadBke('{id}');">{name}</a></td>
            <td class="align-c" style="vertical-align:middle"></td><td class="align-c" style="vertical-align:middle"></td>
            <td class="align-c" style="vertical-align: middle">1</td><td class="align-c" style="vertical-align: middle">0</td>
            <td class="align-c" style="vertical-align:middle">{date}</td>
            <td class="align-c"></td><td class="align-c"></td><td class="align-c"></td><td class="align-c"></td>
        </tr>
        """;

    public static string SearchPage(int pageId, string? rows = null, int page = 1, int pages = 1, int total = 0, bool empty = false) => $$"""
        <html><head><title>Tra cứu tờ khai_Khai Thuế_KH Doanh nghiệp_Thue dien tu</title>
        <script>
        function downloadTkhai(msgId){ window.location.href='/etaxnnt/Request?dse_sessionId={{SessionId}}&dse_applicationId=-1&dse_operationName=traCuuToKhaiProc&dse_pageId={{pageId}}&dse_processorState=viewTraCuuTkhai&dse_processorId={{ProcessorId}}&dse_nextEventName=downTkhai&messageId='+msgId; }
        var chkFile = '';
        </script></head><body>
        <form name="traCuuKhaiForm" method="post" action="/etaxnnt/Request" id='traCuuKhaiForm'>
        <input type="hidden" name="dse_sessionId" value="{{SessionId}}" />
        <input type="hidden" name="dse_applicationId" value="-1" />
        <input type="hidden" name="dse_operationName" value="traCuuToKhaiProc" />
        <input type="hidden" name="dse_pageId" value="{{pageId}}" />
        <input type="hidden" name="dse_processorState" value="viewTraCuuTkhai" />
        <input type="hidden" name="dse_processorId" value="{{ProcessorId}}" />
        <input type="hidden" name="dse_errorPage" value="error_page.jsp" />
        <input type="hidden" name="dse_nextEventName" value="" />
        <input type="hidden" name="pn" value="1" />
        <!--                 <input type="hidden" id="kyKKhaiTuKyMQ" name="kyKKhaiTuKyMQ" /> -->
        {{(empty ? "<div>Chưa có tờ khai nào được gửi thỏa mãn điều kiện tra cứu trên!</div>" : "")}}
        {{(rows == null ? "" : $"""
            <script language='javascript'>var aGotoURL = '/etaxnnt/Request?dse_sessionId={SessionId}&dse_applicationId=-1&dse_operationName=traCuuToKhaiProc&dse_pageId={pageId}&dse_processorState=viewTraCuuTkhai&dse_processorId={ProcessorId}&dse_errorPage=error_page.jsp&dse_nextEventName=query&';</script><div id="currAcc" align="right" class="table_headerto" style="display:block" >&nbsp;{page}&nbsp; Trang {page}/<b>{pages}</b>. Có <b>{total}</b> bản ghi. Đến trang <input id="gotoPageNO_listTKhai" type="text" size="1"/></div>
            <table><thead><tr><th>STT</th><th>Mã giao dịch</th></tr></thead>
            <tbody id="allResultTableBody">
            {rows}
            </tbody></table>
            """)}}
        </form></body></html>
        """;

    public static string NoticePage(int pageId, params (string Id, string Number, string Title, string Date)[] notices) => $"""
        <html><body>
        <form name="tkhaiForm" method="post" action="/etaxnnt/Request" id='tkhaiForm'>
        <input type="hidden" name="dse_sessionId" value="{SessionId}" />
        <input type="hidden" name="dse_pageId" value="{pageId}" />
        <input type="hidden" name="dse_processorState" value="dsTBaoViewPage" />
        <input type="hidden" name="dse_processorId" value="{ProcessorId}" />
        <input type="hidden" id="messageId" name="messageId" />
        <div id="currAcc">&nbsp;1&nbsp; Trang 1/<b>1</b>. Có <b>{notices.Length}</b> bản ghi.</div>
        <table id="tbl_tracuu" border="1"><thead><tr class="header"><th>STT</th><th>Số thông báo/Mã giao dịch VAN</th><th>Thông báo</th><th>Ngày gửi</th><th>Người gửi</th></tr></thead>
        <tbody>
        {string.Concat(notices.Select((n, i) => $"""
            <tr><td class="align-c">{i + 1}</td>
            <td class="align-c" style="width:190px"><a title="Tải về file thông báo" href="#" onclick="downloadFile('{n.Id}'); return false;">
            {n.Number}
            </a></td>
            <td class="align-l">{n.Title}</td><td class="align-c">{n.Date}</td><td class="align-c"></td></tr>
            """))}
        </tbody></table></form></body></html>
        """;

    public const string TimeoutPage = """
        <script>if(top != self){ top.window.location='/etaxnnt/jsp/timeout.jsp?dse_operationName=traCuuToKhaiProc&dse_processorState=viewTraCuuTkhai&dse_nextEventName=query'; }</script>
        """;

    public static string MissingFilePage(int pageId) => SearchPage(pageId).Replace("var chkFile = '';", "var chkFile = '1';");

    public static string ReturnXml(string taxCode) => $"""
        <?xml version="1.0" encoding="UTF-8"?><HSoThueDTu xmlns="http://kekhaithue.gdt.gov.vn/TKhaiThue"><HSoKhaiThue id="_NODE_TO_SIGN"><TTinChung>
        <TTinTKhaiThue><TKhaiThue><maTKhai>842</maTKhai><tenTKhai>TỜ KHAI THUẾ GIÁ TRỊ GIA TĂNG</tenTKhai><loaiTKhai>C</loaiTKhai>
        <KyKKhaiThue><kieuKy>Q</kieuKy><kyKKhai>3/2026</kyKKhai></KyKKhaiThue></TKhaiThue>
        <NNT><mst>{taxCode}</mst><tenNNT>CÔNG TY KIỂM THỬ</tenNNT></NNT></TTinTKhaiThue></TTinChung></HSoKhaiThue></HSoThueDTu>
        """.Trim();

    public static string NoticeXml(string taxCode) => $"""
        <?xml version="1.0" encoding="UTF-8"?><TBaoThueDTu xmlns="http://kekhaithue.gdt.gov.vn/TBaoThue"><TBaoThue id="_NODE_TO_SIGN"><TTinChung>
        <CQT><maCQT>00000</maCQT></CQT><NNhanTBaoThue><maNNhan>{taxCode}</maNNhan></NNhanTBaoThue>
        <TTinTBaoThue><maTBao>844</maTBao><tenTBao>V/v: Xác nhận nộp hồ sơ thuế điện tử</tenTBao></TTinTBaoThue></TTinChung></TBaoThue></TBaoThueDTu>
        """.Trim();
}
