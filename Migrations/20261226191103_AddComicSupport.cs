using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BookHeaven.Core.Migrations;

/// <inheritdoc />
public partial class _20261226191103_AddComicSupport : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "ReadingDirection",
            table: "Books",
            type: "INTEGER",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<decimal>(
            name: "Volume",
            table: "Books",
            type: "TEXT",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "BookCredits",
            columns: table => new
            {
                BookCreditId = table.Column<Guid>(type: "TEXT", nullable: false),
                BookId = table.Column<Guid>(type: "TEXT", nullable: false),
                AuthorId = table.Column<Guid>(type: "TEXT", nullable: false),
                Role = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                UpdatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_BookCredits", x => x.BookCreditId);
                table.ForeignKey(
                    name: "FK_BookCredits_Authors_AuthorId",
                    column: x => x.AuthorId,
                    principalTable: "Authors",
                    principalColumn: "AuthorId",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_BookCredits_Books_BookId",
                    column: x => x.BookId,
                    principalTable: "Books",
                    principalColumn: "BookId",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_BookCredits_AuthorId",
            table: "BookCredits",
            column: "AuthorId");

        migrationBuilder.CreateIndex(
            name: "IX_BookCredits_BookId",
            table: "BookCredits",
            column: "BookId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "BookCredits");

        migrationBuilder.DropColumn(
            name: "ReadingDirection",
            table: "Books");

        migrationBuilder.DropColumn(
            name: "Volume",
            table: "Books");
    }
}
