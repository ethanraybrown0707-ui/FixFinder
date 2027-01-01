.import --csv people.csv people
SELECT name, says, mark IS NULL, typeof(mark) FROM people;
.nullvalue none
SELECT name, mark FROM people;
