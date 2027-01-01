CREATE TABLE marks (name TEXT, mark INTEGER);
.mode csv
.import --skip 1 marks.csv marks
SELECT COUNT(*), SUM(mark) FROM marks;
