namespace CardReaderAPI.Models
{
    public class UserRequest
    {
        public string FirstName { get; set; } = string.Empty;
        public string LastName { get; set; } = string.Empty;
        public string CardUid { get; set; } = string.Empty;
    }
}