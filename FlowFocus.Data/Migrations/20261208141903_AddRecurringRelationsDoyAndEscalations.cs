using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FlowFocus.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddRecurringRelationsDoyAndEscalations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "BasePriorityId",
                table: "Tasks",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RecurrenceDay",
                table: "Tasks",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RecurrenceMonth",
                table: "Tasks",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RecurringRuleId",
                table: "TaskRelations",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Scope",
                table: "TaskRelations",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "IsRecurring",
                table: "PriorityEscalations",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "RecurringRelationRules",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    LastChangesOn = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Type = table.Column<int>(type: "INTEGER", nullable: false),
                    Scope = table.Column<int>(type: "INTEGER", nullable: false),
                    SourceSeriesId = table.Column<int>(type: "INTEGER", nullable: true),
                    SourceTaskId = table.Column<int>(type: "INTEGER", nullable: true),
                    TargetSeriesId = table.Column<int>(type: "INTEGER", nullable: true),
                    TargetTaskId = table.Column<int>(type: "INTEGER", nullable: true),
                    LastLinkedSourceTaskId = table.Column<int>(type: "INTEGER", nullable: true),
                    LastLinkedTargetTaskId = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecurringRelationRules", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RecurringRelationRules_Tasks_SourceTaskId",
                        column: x => x.SourceTaskId,
                        principalTable: "Tasks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_RecurringRelationRules_Tasks_TargetTaskId",
                        column: x => x.TargetTaskId,
                        principalTable: "Tasks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TaskRelations_RecurringRuleId",
                table: "TaskRelations",
                column: "RecurringRuleId");

            migrationBuilder.CreateIndex(
                name: "IX_RecurringRelationRules_SourceSeriesId",
                table: "RecurringRelationRules",
                column: "SourceSeriesId");

            migrationBuilder.CreateIndex(
                name: "IX_RecurringRelationRules_SourceTaskId",
                table: "RecurringRelationRules",
                column: "SourceTaskId");

            migrationBuilder.CreateIndex(
                name: "IX_RecurringRelationRules_TargetSeriesId",
                table: "RecurringRelationRules",
                column: "TargetSeriesId");

            migrationBuilder.CreateIndex(
                name: "IX_RecurringRelationRules_TargetTaskId",
                table: "RecurringRelationRules",
                column: "TargetTaskId");

            migrationBuilder.Sql("UPDATE Tasks SET BasePriorityId = PriorityId WHERE BasePriorityId IS NULL AND PriorityId IS NOT NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RecurringRelationRules");

            migrationBuilder.DropIndex(
                name: "IX_TaskRelations_RecurringRuleId",
                table: "TaskRelations");

            migrationBuilder.DropColumn(
                name: "BasePriorityId",
                table: "Tasks");

            migrationBuilder.DropColumn(
                name: "RecurrenceDay",
                table: "Tasks");

            migrationBuilder.DropColumn(
                name: "RecurrenceMonth",
                table: "Tasks");

            migrationBuilder.DropColumn(
                name: "RecurringRuleId",
                table: "TaskRelations");

            migrationBuilder.DropColumn(
                name: "Scope",
                table: "TaskRelations");

            migrationBuilder.DropColumn(
                name: "IsRecurring",
                table: "PriorityEscalations");
        }
    }
}
