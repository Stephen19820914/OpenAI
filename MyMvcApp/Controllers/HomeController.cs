using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using MyMvcApp.Models;
using OpenAI.Chat;
using Microsoft.Data.SqlClient;
using Dapper;
using System.Text.Json;
using System.Text.Encodings.Web;

namespace MyMvcApp.Controllers;

public class HomeController : Controller
{
    private readonly ILogger<HomeController> _logger;
    private readonly IConfiguration Configuration;

    public HomeController(ILogger<HomeController> logger, IConfiguration _configuration)
    {
        _logger = logger;
        Configuration = _configuration;
    }

    public IActionResult Index()
    {
        return View();
    }

    // 假設這是你的後端 API 方法
    public async Task<string> GetSqlFromAi(string userQuestion)
    {
        #region 
        // 1. 定義你的資料庫結構 (這就是告訴它模樣)
        // 如果資料表很少，直接寫死在這裡最快
        string dbSchema = "";
        switch (true)
        {
            case true:
            default:
                dbSchema = @"
                        Table: ahm_work (各案資料)
                        Columns: 
                        - WorkCode (char(10), 工地代號)
                        - WorkSno (int, 工地序(文字型態))
                        - Name (char(80), 工地名稱(文字型態))
                        - BankCode (int, 房屋款行庫代號)
                        - bankName (char(80), 房屋款行庫名稱)
                        - bankcount (char(80)),房屋款戶名)

                        Table: ahm_ashouse (可售標的物-房屋)
                        Columns: 
                        - WorkSno (int, 工地序)
                        - Hcode (char(12), 房屋代號)
                        - Contcode (char(12), 合約代號)
                        
                        Table: ahm_aspark (可售標的物-車位)
                        Columns: 
                        - WorkSno (int, 工地序)
                        - Hcode (char(12), 車位代號)
                        - Contcode (char(12), 合約代號)

                        Table: ahm_contract (簽約客戶基本資料)
                        Columns: 
                        - WorkSno (int, 工地序)
                        - Contcode (char(12), 合約代號)
                        - name (char(80), 客戶名稱)
                        - id (char(20), 身份證號)
                        - tel1 (char(20), 電話1)
                        - tel2 (char(20), 電話2)
                        - tel3 (char(20), 電話3)
                        - s1 (char(20), 虛擬帳號)
                        - email (varchar(255), E-MAIL)
                        - contprice (float, 合約總價)

                        Table: ahm_lcont (客戶繳款總表)
                        Columns: 
                        - WorkSno (int, 工地序)
                        - Contcode (char(12), 合約代號)
                        - Sno (int, 序號)
                        - SFlgName (char(80), 期別名稱)
                        - lastDay (datetime, 繳款期限)
                        - HcPay (float, 應收房屋款金額)
                        - LcPay (float, 應收土地款金額)
                        - HcAmt (float, 實收房屋款金額)
                        - LcAmt (float, 實收土地款金額)

                        Table: ahm_invoice (客戶繳款明細 (含發票))
                        Columns: 
                        - WorkSno (int, 工地序)
                        - Contcode (char(12), 合約代號)
                        - Sno (int, 序號)
                        - SFlgName (char(80), 期款名稱)
                        - Sdate (datetime, 收款日期)
                        - Hc0 (float, 實收房屋款金額)
                        - Lc0 (float, 實收土地款金額)
                        - HInvNo (char(20), 房屋款發票號碼)
                        - HInvDate (datetime, 房屋款發票日期)
                        - LInvNo (char(20), 土地款發票號碼)
                        - LInvDate (datetime, 土地款發票日期)
                        - mcode (char(20), 收款單號)
                    ";
                break;
        }
#endregion
        // 1. 建立 Client (如果你沒有用 Dependency Injection，直接 new 出來最快)
        ChatClient client = new(model: "gpt-4o", apiKey: "");

        // 2. 準備訊息 (官方套件把 System 和 User 分得很清楚)
        List<ChatMessage> messages = new()
        {
            new SystemChatMessage($"你是一個 SQL 寫手。這是我的資料庫結構：\n{dbSchema}\n 請只回傳 MS-SQL 指令，並去掉欄位資料前後的空白部分，不要廢話。"),
            new UserChatMessage(userQuestion)
        };

        
        try
        {
            // 3. 向OPENAI發送請求
            ChatCompletion completion = await client.CompleteChatAsync(messages);

            // 4. 取得回應內容
            string sql = completion.Content[0].Text.Replace("sql","").Replace('`',' ').Replace('\n',' ').TrimStart().TrimEnd();



            //確認剛剛的回應內容(SQL)是否為查詢指令
            if (string.IsNullOrWhiteSpace(sql) ||
                !sql.StartsWith("SELECT", StringComparison.OrdinalIgnoreCase))
            {
                return "error:Only SELECT statements are allowed.";
            }

           // 4. 將剛剛的回應內容(SQL), 使用 Dapper 執行查詢
            using var conn = new SqlConnection(Configuration.GetConnectionString("GcmisConnectionString"));
            var data = await conn.QueryAsync(sql);

            var options = new JsonSerializerOptions
            {
                // ★ 關鍵設定：告訴它不要轉義中文字
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                WriteIndented = true // (選填) 讓 JSON 排版漂亮一點
            };

            var result = JsonSerializer.Serialize(data, options);

            // 5. 將查詢結果回傳給 AI，請它幫忙整理答案
            List<ChatMessage> messages1 = new()
            {
                new SystemChatMessage(@"
                    你是一個資料分析師。
                    請根據【資料庫查詢結果】回答使用者的問題。
                    
                    【鐵律】：
                    1. 絕對禁止修改資料中的任何值 (尤其是人名、遮罩符號)。
                    3. 直接從資料中提取答案，不要自己編造。
                "),
                new UserChatMessage($@"
                    
                    【資料庫查詢結果 (JSON)】：
                    {result}

                    根據查詢結果，回答使用者。
                ")
            };

            // 2. 【關鍵步驟】建立 Options 並設定 Temperature = 0
            /*ChatCompletionOptions options1 = new()
            {
                Temperature = 0f, // ★ 設定為 0，讓 AI 失去創意，只會死板地回答 (解決改名問題)
                //MaxOutputTokenCount = 800 // (選填) 限制回應長度
            };*/

            ChatCompletion completion1 = await client.CompleteChatAsync(messages1);

            // 6. 取得回應內容
            string resultl = completion1.Content[0].Text;









            return resultl;
        }
        catch (Exception ex)
        {
            // 處理連線錯誤或額度不足
            return $"Error: {ex.Message}";
            throw;
        }
    }

    public IActionResult Privacy()
    {
        return View();
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }
}
