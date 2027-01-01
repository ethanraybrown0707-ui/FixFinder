CREATE TABLE marks (name TEXT, mark INTEGER);
.import marks.txt marks
.separator " = "
SELECT name, mark + 1 FROM marks;
