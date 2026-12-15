# Test sonuç dosyalarındaki (TRX) başarısız testleri GitHub Actions hata notu olarak yazar
import glob
import sys
import xml.etree.ElementTree as ET

NS = {"t": "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"}


def escape(text):
    return text.replace("%", "%25").replace("\r", "").replace("\n", "%0A")


failed = 0
total = 0
for path in glob.glob("**/TestResults/*.trx", recursive=True):
    root = ET.parse(path).getroot()
    for result in root.iterfind(".//t:UnitTestResult", NS):
        total += 1
        if result.get("outcome") != "Failed":
            continue
        failed += 1
        message = result.findtext(".//t:ErrorInfo/t:Message", default="", namespaces=NS)
        stack = result.findtext(".//t:ErrorInfo/t:StackTrace", default="", namespaces=NS)
        stack = "\n".join(stack.strip().splitlines()[:6])
        print(f"::error title={escape(result.get('testName', '?'))}::{escape(message.strip()[:1500] + chr(10) + stack)}")

print(f"::notice title=Test sonuçları::{total} test çalıştı, {total - failed} geçti, {failed} başarısız")
# Hiç test bulunamadıysa başarılı sayılmasın
sys.exit(1 if total == 0 else 0)
