-- Subconjunto mínimo de las tablas compartidas (backend-core / backend-clases) que usa el
-- módulo de evaluaciones y avance. Solo para pruebas de integración en una base temporal.
CREATE TABLE school (id INT PRIMARY KEY, name TEXT NOT NULL, school_zone_id INT);
CREATE TABLE grade (id INT PRIMARY KEY, numero SMALLINT NOT NULL);
CREATE TABLE "group" (id INT PRIMARY KEY, section TEXT NOT NULL, school_id INT NOT NULL REFERENCES school(id), grade_id INT NOT NULL REFERENCES grade(id));
CREATE TABLE "user" (id UUID PRIMARY KEY, name TEXT NOT NULL, father_last_name TEXT NOT NULL, mother_last_name TEXT, school_zone_id INT);
CREATE TABLE user_school (user_id UUID NOT NULL, school_id INT NOT NULL);
CREATE TABLE user_group (user_id UUID NOT NULL, group_id INT NOT NULL);
CREATE TABLE student (id UUID PRIMARY KEY, name TEXT NOT NULL, father_last_name TEXT NOT NULL, mother_last_name TEXT, curp TEXT, school_id INT);
CREATE TABLE registration (id SERIAL PRIMARY KEY, student_id UUID NOT NULL, group_id INT NOT NULL, school_year_id INT NOT NULL);
CREATE TABLE student_attention_area (student_id UUID NOT NULL, attention_area_id INT NOT NULL);
CREATE TABLE materiales (id INT PRIMARY KEY, titulo TEXT NOT NULL);
CREATE TABLE asignaciones (id INT PRIMARY KEY, material_id INT NOT NULL, fecha_asignacion TIMESTAMPTZ NOT NULL DEFAULT NOW(), fecha_limite TIMESTAMPTZ, instrucciones TEXT);
CREATE TABLE asignacion_alumnos (id SERIAL PRIMARY KEY, asignacion_id INT NOT NULL, alumno_id UUID NOT NULL, estado TEXT NOT NULL, fecha_completado TIMESTAMPTZ, retroalimentacion TEXT);
