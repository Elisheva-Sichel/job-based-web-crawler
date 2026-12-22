using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Crawler.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "jobs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    url = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                    starting_host = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    max_depth = table.Column<int>(type: "integer", nullable: false),
                    max_pages = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    failure_reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    pages_discovered = table.Column<int>(type: "integer", nullable: false),
                    pages_processed = table.Column<int>(type: "integer", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_jobs", x => x.id);
                    table.CheckConstraint("ck_jobs_max_depth", "max_depth BETWEEN 0 AND 5");
                    table.CheckConstraint("ck_jobs_progress", "pages_processed <= pages_discovered");
                    table.CheckConstraint("ck_jobs_status", "status IN ('Pending','Running','Completed','Failed','Canceled')");
                });

            migrationBuilder.CreateTable(
                name: "pages",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    job_id = table.Column<Guid>(type: "uuid", nullable: false),
                    url = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                    depth = table.Column<int>(type: "integer", nullable: false),
                    parent_page_id = table.Column<long>(type: "bigint", nullable: true),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    http_status_code = table.Column<int>(type: "integer", nullable: true),
                    outgoing_link_count = table.Column<int>(type: "integer", nullable: false),
                    internal_link_count = table.Column<int>(type: "integer", nullable: false),
                    domain_link_ratio = table.Column<double>(type: "double precision", nullable: true),
                    error = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    crawled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pages", x => x.id);
                    table.CheckConstraint("ck_pages_ratio", "domain_link_ratio IS NULL OR domain_link_ratio BETWEEN 0 AND 1");
                    table.CheckConstraint("ck_pages_status", "status IN ('Crawled','SkippedNotHtml','Failed')");
                    table.ForeignKey(
                        name: "fk_pages_jobs_job_id",
                        column: x => x.job_id,
                        principalTable: "jobs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_pages_pages_parent_page_id",
                        column: x => x.parent_page_id,
                        principalTable: "pages",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "page_edges",
                columns: table => new
                {
                    job_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_page_id = table.Column<long>(type: "bigint", nullable: false),
                    to_url = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                    is_internal = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_page_edges", x => new { x.job_id, x.from_page_id, x.to_url });
                    table.ForeignKey(
                        name: "fk_page_edges_jobs_job_id",
                        column: x => x.job_id,
                        principalTable: "jobs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_page_edges_pages_from_page_id",
                        column: x => x.from_page_id,
                        principalTable: "pages",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_jobs_created_at_id",
                table: "jobs",
                columns: new[] { "created_at", "id" },
                descending: new bool[0]);

            migrationBuilder.CreateIndex(
                name: "ix_page_edges_from_page_id",
                table: "page_edges",
                column: "from_page_id");

            migrationBuilder.CreateIndex(
                name: "ix_pages_parent_page_id",
                table: "pages",
                column: "parent_page_id");

            migrationBuilder.CreateIndex(
                name: "ux_pages_job_id_url",
                table: "pages",
                columns: new[] { "job_id", "url" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "page_edges");

            migrationBuilder.DropTable(
                name: "pages");

            migrationBuilder.DropTable(
                name: "jobs");
        }
    }
}
