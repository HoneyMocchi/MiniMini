using System;
using System.Collections.Generic;
using System.IO;
using System.Net;

namespace MiniMini
{
    // 선택은 이 PC의 별도 파일에만 저장합니다. 공유 사본, 그룹 원장, 친구 정보에 포함하지 않습니다.
    // 외부 주소와 좌표는 고정합니다. 클라이언트가 넘긴 경로나 임의 주소를 요청하지 않습니다.
    static class StudioWeather
    {
        static readonly Dictionary<string,string> Cities = new Dictionary<string,string> {
            {"서울","37.5665,126.9780"},{"인천","37.4563,126.7052"},{"성남","37.4200,127.1265"},
            {"수원","37.2636,127.0286"},{"안양","37.3943,126.9568"},{"대전","36.3504,127.3845"},
            {"대구","35.8714,128.6014"},{"광주","35.1595,126.8526"},{"부산","35.1796,129.0756"},
            {"울산","35.5384,129.3114"},{"제주","33.4996,126.5312"},{"춘천","37.8813,127.7298"},
            {"전주","35.8242,127.1480"},{"청주","36.6424,127.4890"},{"세종","36.4800,127.2890"}
        };
        static readonly object Gate = new object();
        static string CityFile { get { return Path.Combine(Paths.Dir,"studio-city.txt"); } }
        static string selected = ReadCity(), snapshot;
        static DateTime fetched, retry;
        static bool loading, failed;
        static int generation;
        static string ReadCity()
        {
            try { var name = File.ReadAllText(CityFile).Trim(); return Cities.ContainsKey(name) ? name : ""; }
            catch (IOException) { return ""; }
            catch (UnauthorizedAccessException) { return ""; }
        }
        public static ApiReply SelectCity(string city)
        {
            if (city == null || (city != "" && !Cities.ContainsKey(city))) return ApiReply.Fail(400,"city");
            lock (Gate)
            {
                if (selected != city)
                {
                    File.WriteAllText(CityFile,city);
                    selected=city; snapshot=null; retry=DateTime.MinValue; generation++; loading=failed=false;
                }
                return ApiReply.Ok(Json.Write(new { city=selected }));
            }
        }
        static ApiReply Result()
        {
            // 수신 데이터는 문자열로 직렬화해 경계를 보존합니다. 화면은 숫자와 시각만 해석합니다.
            return ApiReply.Ok(Json.Write(new {city=selected, cities=Cities.Keys, failed, loading,
                forecast=snapshot, fetched=snapshot==null ? "" : fetched.ToString("o")}));
        }
        public static ApiReply Get(bool refresh)
        {
            int revision; string[] coords;
            lock(Gate)
            {
                if (!refresh || selected=="" || loading || DateTime.UtcNow<retry) return Result();
                revision=generation; coords=Cities[selected].Split(','); loading=true;
            }
            // HTTP 처리 스레드에서만 실행합니다. 날씨 응답을 기다리면서 펜 측정이나 화면 표시를 막지 않습니다.
            string payload=null;
            try
            {
                var request=(HttpWebRequest)WebRequest.Create("https://api.open-meteo.com/v1/forecast?latitude="+coords[0]+"&longitude="+coords[1]+
                    "&current=temperature_2m,weather_code,cloud_cover&daily=sunrise,sunset&timezone=Asia%2FSeoul&forecast_days=2");
                request.Timeout=6500; request.ReadWriteTimeout=6500; request.AllowAutoRedirect=false;
                request.UserAgent="MiniMini/0.5.0 (personal desktop)";
                using(var response=(HttpWebResponse)request.GetResponse())
                using(var reader=new StreamReader(response.GetResponseStream()))
                {
                    var buf=new char[32768]; int len=reader.ReadBlock(buf,0,buf.Length);
                    if(response.StatusCode==HttpStatusCode.OK && len<buf.Length)
                    {
                        var text=new string(buf,0,len); var data=Json.Parse(text);
                        if(data!=null && data.ContainsKey("current") && data.ContainsKey("daily"))payload=text;
                    }
                }
            }
            catch(Exception) { /* 연결 실패는 원장을 건드리지 않고 직전 결과의 시각과 함께 표시합니다. */ }
            lock(Gate)
            {
                if(revision==generation)
                {
                    loading=false;failed=payload==null;
                    if(!failed){snapshot=payload;fetched=DateTime.UtcNow;}
                    retry=DateTime.UtcNow.AddMinutes(failed?5:15);
                }
                return Result();
            }
        }
    }
}
