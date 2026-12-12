namespace FocusGuard.Services;

/// <summary>Shared academic field & subject catalog for multi-field Study-Only YouTube filtering.</summary>
public static class StudyCatalog
{
    public static readonly (string Field, string[] Subjects)[] Entries =
    [
        ("Computer Science & IT",
        [
            "Computer Networks", "Data Structures & Algorithms", "Database Management Systems",
            "Operating Systems", "Object Oriented Programming", "Software Engineering",
            "System Design", "Compiler Design", "Computer Architecture",
            "Machine Learning", "Artificial Intelligence", "Deep Learning",
            "Cybersecurity", "Cloud Computing", "Web Development", "Python", "Java", "C++", "SQL"
        ]),
        ("Engineering & Core",
        [
            "Engineering Mathematics", "Digital Electronics", "Signal Processing",
            "Control Systems", "Thermodynamics", "Fluid Mechanics",
            "Strength of Materials", "Electrical Circuits", "VLSI Design", "Embedded Systems"
        ]),
        ("Mathematics & Science",
        [
            "Mathematics", "Calculus", "Linear Algebra", "Probability & Statistics",
            "Discrete Mathematics", "Differential Equations", "Physics", "Quantum Mechanics",
            "Electromagnetism", "Organic Chemistry", "Inorganic Chemistry",
            "Physical Chemistry", "Biology", "Biotechnology"
        ]),
        ("Medical & Healthcare",
        [
            "Human Anatomy", "Human Physiology", "Biochemistry", "Pathology",
            "Pharmacology", "Microbiology", "Community Medicine", "General Medicine", "Surgery"
        ]),
        ("Commerce, Finance & Business",
        [
            "Financial Accounting", "Cost Accounting", "Microeconomics", "Macroeconomics",
            "Corporate Finance", "Investment Analysis", "Marketing Management",
            "Business Law", "Taxation", "Auditing"
        ]),
        ("Arts, Law & Humanities",
        [
            "World History", "Modern History", "Political Science", "Constitutional Law",
            "Indian Polity", "Geography", "Sociology", "Psychology", "Philosophy", "English Literature"
        ]),
        ("Competitive Exams",
        [
            "GATE", "UPSC", "JEE", "NEET", "CAT", "GRE", "GMAT", "IELTS"
        ]),
        ("Languages & Design",
        [
            "Communication Skills", "Spanish", "French", "German", "Japanese",
            "UI/UX Design", "Figma", "3D Modeling"
        ])
    ];

    public static IReadOnlyList<string> AllFields { get; } =
        Entries.Select(e => e.Field).ToArray();

    public static IReadOnlyList<string> GetSubjectsForFields(IEnumerable<string> selectedFields)
    {
        var set = selectedFields.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var list = set.Count == 0
            ? Entries.SelectMany(e => e.Subjects)
            : Entries.Where(e => set.Contains(e.Field)).SelectMany(e => e.Subjects);

        return list.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }
}
