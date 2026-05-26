using System.ComponentModel.DataAnnotations;

namespace FleetIQ.Models;

public class Expense
{
    public int Id { get; set; }
    public int VehicleId { get; set; }
    public Vehicle? Vehicle { get; set; }

    public DateTime Date { get; set; } = DateTime.Today;
    public ExpenseCategory Category { get; set; } = ExpenseCategory.Miscellaneous;

    [MaxLength(120)]
    public string Vendor { get; set; } = string.Empty;

    [Range(typeof(decimal), "0.01", "999999999999999999", ErrorMessage = "Expense amount must be greater than 0.")]
    public decimal Amount { get; set; }

    [MaxLength(500)]
    public string Notes { get; set; } = string.Empty;
}

public enum ExpenseCategory
{
    CarPayment,
    Insurance,
    Maintenance,
    Repair,
    Cleaning,
    CarWash,
    Registration,
    Parking,
    Tolls,
    Supplies,
    Miscellaneous
}
