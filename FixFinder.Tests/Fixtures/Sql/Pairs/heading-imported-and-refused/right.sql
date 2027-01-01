CREATE TABLE marks (name TEXT, mark INTEGER CHECK (mark <= 100));
.import --skip 1 --csv marks.csv marks
SELECT COUNT(*), SUM(mark) FROM marks;
