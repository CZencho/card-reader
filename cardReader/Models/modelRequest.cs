namespace CardReaderAPI.Models
{
    public class UserRequest
    {
        public string FirstName { get; set; } = string.Empty;
        public string LastName { get; set; } = string.Empty;
        public string CardUid { get; set; } = string.Empty;

        // Boş bırakılırsa: yeni kullanıcıda aktif, güncellemede mevcut değer korunur
        public bool? IsActive { get; set; }

        // Kartın son geçerli günü (dahil). Boşsa süresiz.
        public DateOnly? ValidUntil { get; set; }

        // Kullanıcının grubu (grup saatleri ve kapı izinleri). Boşsa genel mesai saatleri geçerlidir.
        public long? GroupId { get; set; }
    }
}
