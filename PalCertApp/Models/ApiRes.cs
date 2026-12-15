
namespace PostalCode.Models
{
    public class ApiRes<T>
    {
        public int status { get; set; }
        public string? message { get; set; }
        public List<T>? Data { get; set; }
    }
}
