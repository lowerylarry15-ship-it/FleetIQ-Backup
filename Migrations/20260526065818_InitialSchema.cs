using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FleetIQ.Migrations
{
    /// <inheritdoc />
    public partial class InitialSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AppSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    DefaultDepreciationPerMile = table.Column<decimal>(type: "TEXT", nullable: false),
                    MaintenanceDueSoonMileageThreshold = table.Column<int>(type: "INTEGER", nullable: false),
                    MaintenanceDueSoonDaysThreshold = table.Column<int>(type: "INTEGER", nullable: false),
                    DefaultRepairReservePerMile = table.Column<decimal>(type: "TEXT", nullable: false),
                    DefaultCleaningCostPerTrip = table.Column<decimal>(type: "TEXT", nullable: false),
                    PreferredCurrencySymbol = table.Column<string>(type: "TEXT", maxLength: 10, nullable: false),
                    DefaultMonthlyInsuranceAllocationMethod = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    DefaultMonthlyPaymentAllocationMethod = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppSettings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "BackupHistories",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    BackupDateTime = table.Column<DateTime>(type: "TEXT", nullable: false),
                    BackupFileName = table.Column<string>(type: "TEXT", maxLength: 260, nullable: false),
                    BackupType = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false),
                    FileSizeBytes = table.Column<long>(type: "INTEGER", nullable: true),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BackupHistories", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Vehicles",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Year = table.Column<int>(type: "INTEGER", nullable: false),
                    Make = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false),
                    Model = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false),
                    Color = table.Column<string>(type: "TEXT", maxLength: 40, nullable: true),
                    BodyType = table.Column<int>(type: "INTEGER", nullable: true),
                    CustomPhotoPath = table.Column<string>(type: "TEXT", maxLength: 260, nullable: true),
                    Vin = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                    LicensePlate = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    CurrentMileage = table.Column<int>(type: "INTEGER", nullable: false),
                    PurchasePrice = table.Column<decimal>(type: "TEXT", nullable: false),
                    PurchaseDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    MonthlyPayment = table.Column<decimal>(type: "TEXT", nullable: false),
                    InsuranceMonthly = table.Column<decimal>(type: "TEXT", nullable: false),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    RegistrationExpiration = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    InspectionExpiration = table.Column<DateOnly>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Vehicles", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Expenses",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    VehicleId = table.Column<int>(type: "INTEGER", nullable: false),
                    Date = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Category = table.Column<int>(type: "INTEGER", nullable: false),
                    Vendor = table.Column<string>(type: "TEXT", maxLength: 120, nullable: false),
                    Amount = table.Column<decimal>(type: "TEXT", nullable: false),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Expenses", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Expenses_Vehicles_VehicleId",
                        column: x => x.VehicleId,
                        principalTable: "Vehicles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ListingSettingSnapshots",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    VehicleId = table.Column<int>(type: "INTEGER", nullable: false),
                    SnapshotDate = table.Column<DateTime>(type: "TEXT", nullable: false),
                    DailyPrice = table.Column<decimal>(type: "TEXT", nullable: false),
                    WeekendPrice = table.Column<decimal>(type: "TEXT", nullable: false),
                    DynamicPricingEnabled = table.Column<bool>(type: "INTEGER", nullable: false),
                    EarlyBirdDiscountPercent = table.Column<decimal>(type: "TEXT", nullable: false),
                    WeeklyDiscountPercent = table.Column<decimal>(type: "TEXT", nullable: false),
                    MonthlyDiscountPercent = table.Column<decimal>(type: "TEXT", nullable: false),
                    MinimumTripDays = table.Column<int>(type: "INTEGER", nullable: false),
                    AdvanceNoticeHours = table.Column<int>(type: "INTEGER", nullable: false),
                    TripBufferHours = table.Column<int>(type: "INTEGER", nullable: false),
                    DeliveryEnabled = table.Column<bool>(type: "INTEGER", nullable: false),
                    AirportDeliveryEnabled = table.Column<bool>(type: "INTEGER", nullable: false),
                    MileageLimitPerDay = table.Column<int>(type: "INTEGER", nullable: false),
                    EarningsPlan = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                    AvailabilityStatus = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ListingSettingSnapshots", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ListingSettingSnapshots_Vehicles_VehicleId",
                        column: x => x.VehicleId,
                        principalTable: "Vehicles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "MaintenanceRecords",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    VehicleId = table.Column<int>(type: "INTEGER", nullable: false),
                    ServiceName = table.Column<string>(type: "TEXT", maxLength: 120, nullable: false),
                    LastCompletedDate = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    LastCompletedMileage = table.Column<int>(type: "INTEGER", nullable: true),
                    DueEveryMiles = table.Column<int>(type: "INTEGER", nullable: true),
                    DueEveryMonths = table.Column<int>(type: "INTEGER", nullable: true),
                    NextDueMileage = table.Column<int>(type: "INTEGER", nullable: true),
                    NextDueDate = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MaintenanceRecords", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MaintenanceRecords_Vehicles_VehicleId",
                        column: x => x.VehicleId,
                        principalTable: "Vehicles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Recommendations",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    VehicleId = table.Column<int>(type: "INTEGER", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Title = table.Column<string>(type: "TEXT", maxLength: 120, nullable: false),
                    Reasoning = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: false),
                    Category = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false),
                    Severity = table.Column<int>(type: "INTEGER", nullable: false),
                    Confidence = table.Column<decimal>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Recommendations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Recommendations_Vehicles_VehicleId",
                        column: x => x.VehicleId,
                        principalTable: "Vehicles",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Trips",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    VehicleId = table.Column<int>(type: "INTEGER", nullable: false),
                    BookingDate = table.Column<DateTime>(type: "TEXT", nullable: false),
                    StartDate = table.Column<DateTime>(type: "TEXT", nullable: false),
                    EndDate = table.Column<DateTime>(type: "TEXT", nullable: false),
                    GrossTripPrice = table.Column<decimal>(type: "TEXT", nullable: false),
                    TuroPayout = table.Column<decimal>(type: "TEXT", nullable: false),
                    Reimbursements = table.Column<decimal>(type: "TEXT", nullable: false),
                    MilesDriven = table.Column<int>(type: "INTEGER", nullable: false),
                    DeliveryEnabled = table.Column<bool>(type: "INTEGER", nullable: false),
                    AirportDeliveryEnabled = table.Column<bool>(type: "INTEGER", nullable: false),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Trips", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Trips_Vehicles_VehicleId",
                        column: x => x.VehicleId,
                        principalTable: "Vehicles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "VehicleValueSnapshots",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    VehicleId = table.Column<int>(type: "INTEGER", nullable: false),
                    SnapshotDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    Mileage = table.Column<int>(type: "INTEGER", nullable: false),
                    TradeInValue = table.Column<decimal>(type: "TEXT", nullable: false),
                    PrivatePartyValue = table.Column<decimal>(type: "TEXT", nullable: false),
                    RetailValue = table.Column<decimal>(type: "TEXT", nullable: true),
                    Source = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false),
                    ValueSource = table.Column<string>(type: "TEXT", maxLength: 120, nullable: true),
                    SourceUrl = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    SourceDate = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    SourceMileage = table.Column<int>(type: "INTEGER", nullable: true),
                    Condition = table.Column<string>(type: "TEXT", maxLength: 40, nullable: true),
                    ConfidenceLevel = table.Column<string>(type: "TEXT", maxLength: 40, nullable: true),
                    SourceNotes = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VehicleValueSnapshots", x => x.Id);
                    table.ForeignKey(
                        name: "FK_VehicleValueSnapshots_Vehicles_VehicleId",
                        column: x => x.VehicleId,
                        principalTable: "Vehicles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "VehicleMarketComps",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    VehicleValueSnapshotId = table.Column<int>(type: "INTEGER", nullable: false),
                    Source = table.Column<string>(type: "TEXT", maxLength: 120, nullable: false),
                    ListingUrl = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    ListingPrice = table.Column<decimal>(type: "TEXT", nullable: false),
                    Mileage = table.Column<int>(type: "INTEGER", nullable: false),
                    Year = table.Column<int>(type: "INTEGER", nullable: false),
                    Make = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false),
                    Model = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false),
                    Trim = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false),
                    DistanceLocation = table.Column<string>(type: "TEXT", maxLength: 120, nullable: false),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VehicleMarketComps", x => x.Id);
                    table.ForeignKey(
                        name: "FK_VehicleMarketComps_VehicleValueSnapshots_VehicleValueSnapshotId",
                        column: x => x.VehicleValueSnapshotId,
                        principalTable: "VehicleValueSnapshots",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Expenses_VehicleId",
                table: "Expenses",
                column: "VehicleId");

            migrationBuilder.CreateIndex(
                name: "IX_ListingSettingSnapshots_VehicleId",
                table: "ListingSettingSnapshots",
                column: "VehicleId");

            migrationBuilder.CreateIndex(
                name: "IX_MaintenanceRecords_VehicleId",
                table: "MaintenanceRecords",
                column: "VehicleId");

            migrationBuilder.CreateIndex(
                name: "IX_Recommendations_VehicleId",
                table: "Recommendations",
                column: "VehicleId");

            migrationBuilder.CreateIndex(
                name: "IX_Trips_VehicleId",
                table: "Trips",
                column: "VehicleId");

            migrationBuilder.CreateIndex(
                name: "IX_VehicleMarketComps_VehicleValueSnapshotId",
                table: "VehicleMarketComps",
                column: "VehicleValueSnapshotId");

            migrationBuilder.CreateIndex(
                name: "IX_VehicleValueSnapshots_VehicleId",
                table: "VehicleValueSnapshots",
                column: "VehicleId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AppSettings");

            migrationBuilder.DropTable(
                name: "BackupHistories");

            migrationBuilder.DropTable(
                name: "Expenses");

            migrationBuilder.DropTable(
                name: "ListingSettingSnapshots");

            migrationBuilder.DropTable(
                name: "MaintenanceRecords");

            migrationBuilder.DropTable(
                name: "Recommendations");

            migrationBuilder.DropTable(
                name: "Trips");

            migrationBuilder.DropTable(
                name: "VehicleMarketComps");

            migrationBuilder.DropTable(
                name: "VehicleValueSnapshots");

            migrationBuilder.DropTable(
                name: "Vehicles");
        }
    }
}
