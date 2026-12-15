using System.Globalization;
using ClosedXML.Excel;

namespace CardReaderAPI.Features.Reports
{
    // Puantaj raporunu Excel dosyasına çevirir: "Özet" ve "Günlük" sayfaları
    public static class AttendanceExcel
    {
        public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

        public static string FileName(AttendanceReport report) =>
            $"Puantaj_{report.From:yyyy-MM-dd}_{report.To:yyyy-MM-dd}.xlsx";

        public static byte[] Build(AttendanceReport report, TimeZoneInfo zone)
        {
            using var workbook = new XLWorkbook();

            var summary = workbook.Worksheets.Add("Özet");
            WriteTitle(summary, report, 8);
            WriteHeader(summary, 3, "Kişi", "Kart UID", "Gelinen Gün", "Toplam Süre (saat)", "Geç Kalınan Gün", "İzinli Gün", "Gelinmeyen Gün", "Eksik Çıkış");
            var row = 4;
            foreach (var s in report.Summary)
            {
                summary.Cell(row, 1).Value = s.Name;
                summary.Cell(row, 2).Value = s.CardUid;
                summary.Cell(row, 3).Value = (double)s.DaysPresent;
                summary.Cell(row, 4).Value = Math.Round(s.TotalMinutes / 60.0, 2);
                summary.Cell(row, 5).Value = (double)s.LateDays;
                summary.Cell(row, 6).Value = (double)s.LeaveDays;
                summary.Cell(row, 7).Value = (double)s.AbsentDays;
                summary.Cell(row, 8).Value = (double)s.MissingExitDays;
                row++;
            }
            SetWidths(summary, 24, 14, 13, 18, 16, 12, 16, 12);

            var daily = workbook.Worksheets.Add("Günlük");
            WriteTitle(daily, report, 9);
            WriteHeader(daily, 3, "Tarih", "Kişi", "Kart UID", "Durum", "Giriş", "Çıkış", "Süre (saat)", "Gecikme (dk)", "Not");
            row = 4;
            foreach (var r in report.Rows)
            {
                daily.Cell(row, 1).Value = r.Date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
                daily.Cell(row, 2).Value = r.Name;
                daily.Cell(row, 3).Value = r.CardUid;
                daily.Cell(row, 4).Value = r.Status;
                daily.Cell(row, 5).Value = LocalTime(r.FirstAccess, zone);
                daily.Cell(row, 6).Value = r.ReadCount > 1 ? LocalTime(r.LastAccess, zone) : string.Empty;
                if (r.ReadCount > 1) daily.Cell(row, 7).Value = Math.Round(r.DurationMinutes / 60.0, 2);
                if (r.IsLate) daily.Cell(row, 8).Value = (double)r.LateMinutes;
                daily.Cell(row, 9).Value = Notes(r);

                var color = r.Status switch
                {
                    AttendanceStatus.Absent => XLColor.FromHtml("#F8D7DA"),
                    AttendanceStatus.OnLeave => XLColor.FromHtml("#D1ECF1"),
                    AttendanceStatus.Late => XLColor.FromHtml("#FFF3CD"),
                    _ => r.MissingExit ? XLColor.FromHtml("#FFE5D0") : null,
                };
                if (color is not null) daily.Range(row, 1, row, 9).Style.Fill.BackgroundColor = color;
                row++;
            }
            SetWidths(daily, 12, 24, 14, 10, 8, 8, 11, 12, 30);

            using var stream = new MemoryStream();
            workbook.SaveAs(stream);
            return stream.ToArray();
        }

        private static string Notes(AttendanceRow r)
        {
            var notes = new List<string>();
            if (r.LeaveType is not null) notes.Add(r.LeaveType);
            if (r.MissingExit) notes.Add("Eksik çıkış");
            return string.Join(", ", notes);
        }

        private static string LocalTime(DateTime? utc, TimeZoneInfo zone) =>
            utc is null ? string.Empty : TimeZoneInfo.ConvertTimeFromUtc(utc.Value, zone).ToString("HH:mm", CultureInfo.InvariantCulture);

        private static void WriteTitle(IXLWorksheet sheet, AttendanceReport report, int columns)
        {
            var title = sheet.Cell(1, 1);
            title.Value = $"Puantaj Raporu: {report.From:dd.MM.yyyy} - {report.To:dd.MM.yyyy}";
            title.Style.Font.Bold = true;
            title.Style.Font.FontSize = 14;
            sheet.Range(1, 1, 1, columns).Merge();
        }

        private static void WriteHeader(IXLWorksheet sheet, int row, params string[] headers)
        {
            for (var i = 0; i < headers.Length; i++)
            {
                var cell = sheet.Cell(row, i + 1);
                cell.Value = headers[i];
                cell.Style.Font.Bold = true;
                cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#E9ECEF");
            }
            sheet.SheetView.FreezeRows(row);
        }

        private static void SetWidths(IXLWorksheet sheet, params double[] widths)
        {
            for (var i = 0; i < widths.Length; i++) sheet.Column(i + 1).Width = widths[i];
        }
    }
}
