CREATE TABLE marks (name TEXT, mark INTEGER);
.mode csv
.import marks.csv marks
SELECT COUNT(*), SUM(mark) FROM marks;
