using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace IskoCheck.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class OfficeHoursContact : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ServiceDays",
                table: "SystemSettings",
                type: "character varying(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "Tue–Sat");

            migrationBuilder.AddColumn<string>(
                name: "ContactNumber",
                table: "Offices",
                type: "character varying(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Hours",
                table: "Offices",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);

            // Office phone lines from data/pup-main-offices.json (directLines, localNumbers), matched by
            // office name; offices without a listing or with a number already set are left alone.
            foreach (var (name, contact) in DirectoryContacts)
            {
                migrationBuilder.Sql(
                    $"UPDATE \"Offices\" SET \"ContactNumber\" = '{contact.Replace("'", "''")}' " +
                    $"WHERE \"Name\" = '{name.Replace("'", "''")}' AND \"ContactNumber\" IS NULL;");
            }
        }

        private static readonly (string Name, string Contact)[] DirectoryContacts =
        [
        ("Office of the President", "Direct 5335-1777 · Local 1658, 1659, 1701, 1702"),
        ("Office of the Executive Vice President", "Direct 5335-1720 · Local 2726"),
        ("Office of the Vice President for Academic Affairs", "Direct 8716-6307, 5335-1718 · Local 3722"),
        ("Office of the Vice President for Campuses", "Direct 5310-0418, 5335-1717 · Local 4710"),
        ("Office of the Vice President for Administration", "Direct 8713-8979 · Local 5706"),
        ("Office of the Vice President for Student Affairs and Services", "Direct 8715-7760, 5335-1715 · Local 6209"),
        ("Office of the Vice President for Research, Extension and Development", "Local 7712, 7233"),
        ("Office of the Vice President for Planning and Finance", "Direct 5335-1716 · Local 8711"),
        ("Office of the University Board Secretary", "Direct 8716-6308, 5335-1732 · Local 1213, 1265"),
        ("University Legal Counsel Office", "Direct 8713-6803, 5335-1722 · Local 1220, 1396"),
        ("Communication Management Office", "Direct 8716-6486, 5335-1724 · Local 1313, 1398, 1363"),
        ("Internal Audit Office", "Local 1388"),
        ("International Relations Office", "Direct 5335-1777 · Local 1185"),
        ("Special Programs and Projects Office", "Direct 8731-1488 · Local 1262"),
        ("Full-Time Delivery Unit", "Local 2399"),
        ("Institute for Data and Statistical Analysis", "Local 2730"),
        ("Inspection Management Office", "Local 2366"),
        ("Information and Communications Technology Office", "Direct 5335-1730 · Local 2107, 2736"),
        ("Quality Assurance Center", "Direct 8713-5574, 5335-1783 · Local 3242"),
        ("Faculty Evaluation Office", "Direct 5335-1772 · Local 3323"),
        ("National Service Training Program Office", "Direct 5335-1727 · Local 3305"),
        ("University Library", "Direct 5310-0416, 5335-1762 · Local 3247"),
        ("Open University System", "Local 3773"),
        ("Graduate School", "Direct 5335-1707 · Local 3372"),
        ("College of Law", "Direct 7543-5629, 5335-1782, 0949-731-4251 · Local 3621, 3655, 3656"),
        ("College of Accountancy and Finance", "Direct 5335-1757, 5335-1714 · Local 3364, 3365"),
        ("College of Arts and Letters", "Direct 5335-1792 · Local 3270, 3217"),
        ("College of Business Administration", "Direct 5335-1725 · Local 3747"),
        ("College of Communication", "Direct 8713-8412, 5335-2371, 5335-1740 · Local 3631, 3253"),
        ("College of Computer and Information Sciences", "Direct 8716-4032, 5335-1768 · Local 3264, 3272"),
        ("College of Education", "Direct 8715-7764, 5335-1763 · Local 3252"),
        ("College of Engineering", "Direct 8716-6273 · Local 3236"),
        ("College of Human Kinetics", "Direct 8716-4035, 5335-1755, 5335-1754 · Local 3333"),
        ("College of Political Science and Public Administration", "Direct 8714-0593, 5335-1771 · Local 3732, 3731"),
        ("College of Science", "Direct 5335-1702 · Local 3269, 3239"),
        ("College of Social Sciences and Development", "Direct 5335-1723 · Local 3334, 3362"),
        ("College of Tourism, Hospitality and Transportation Management", "Direct 8715-1426 · Local 3376"),
        ("Institute of Technology", "Local 3290"),
        ("Human Resource Management Department", "Direct 8716-4034, 5335-1759 · Local 5445, 5390, 5301"),
        ("Medical Services Department", "Direct 5335-1745 · Local 5385, 5379"),
        ("University Security and Safety Office", "Direct 8716-8981 · Local 5320, 5319"),
        ("Procurement Management Office", "Direct 8713-1504 · Local 5391, 5387"),
        ("Property and Supply Management Office", "Direct 5335-1728 · Local 5188, 5392"),
        ("Disaster Resilience Institute", "Local 5175"),
        ("General Administrative Support Services", "Local 5734"),
        ("Facility Management Office", "Local 5308, 5714"),
        ("M.H. del Pilar Campus", "Local 5381"),
        ("Physical Planning and Development Office", "Direct 8731-1488, 5335-1769 · Local 5204, 5329"),
        ("PUP Press", "Local 5317"),
        ("University Records Management Office", "Local 5386"),
        ("Office of the University Registrar", "Local 6100, 6360, 6389"),
        ("Office of the Student Services", "Direct 5335-1761 · Local 6352, 6338"),
        ("Office of Scholarship and Financial Assistance", "Direct 5335-1764 · Local 6339"),
        ("Office of the Counseling and Psychological Services", "Local 6321, 6384"),
        ("Alumni Relations and Career Development Office", "Direct 8714-0593, 5335-1756 · Local 6340, 6361, 6382"),
        ("Sports Development Program Office", "Local 6393"),
        ("University Center for Culture and the Arts", "Direct 8713-7369 · Local 6290"),
        ("Accounting Department", "Direct 5335-1784 · Local 8295, 8741"),
        ("Budget Services Office", "Direct 8713-8996 · Local 8279"),
        ("Fund Management Office", "Direct 5335-1750 · Local 8297"),
        ("Institutional Planning Office", "Direct 8713-1488, 5335-1752 · Local 8257, 8302"),
        ("Resource Generation Office", "Direct 5335-1785 · Local 8254"),
        ("Provident Fund Office", "Local 8335"),
        ("Research Management and Intellectual Property Office", "Direct 5335-1767 · Local 7235, 7705, 7357"),
        ("Extension Management Office", "Direct 5335-1767 · Local 7176"),
        ("Research Institute for Sustainable Engineering", "Direct 5335-1736 · Local 7219"),
        ("Institutional Quality Management Office", "Local 7184"),
        ("Research Publications Office", "Direct 8716-6256, 5335-1765 · Local 7224, 7232"),
        ("Research Institute for Culture and Language", "Local 7314"),
        ("Research Institute for Science and Technology", "Direct 5335-1770 · Local 7394, 7283"),
        ("Gender-Equity, Diversity, and Social Inclusion Office", "Local 7306"),
        ("Research Institute for Strategic Foresight and Innovation", "Local 7181"),
        ("Research Institute for Sustainability", "Direct 8716-4030 · Local 7704"),
        ("Innovation and Commercialization Office", "Local 7742, 7743"),
        ("COA Field Office", "Local 8735, 8261"),
        ("Faculty Union", "Local 3229"),
        ];

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ServiceDays",
                table: "SystemSettings");

            migrationBuilder.DropColumn(
                name: "ContactNumber",
                table: "Offices");

            migrationBuilder.DropColumn(
                name: "Hours",
                table: "Offices");
        }
    }
}
