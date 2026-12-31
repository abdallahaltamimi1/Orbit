# Lesson evaluation cases

One folder for each lesson. Everything here was written for ORBIT's own evaluation. It is from no book and names no real person.

- `lesson.json`: subject, grade, language, topic, strategy and duration of the request.
- `source.txt`: the only source the lesson may use. The last sections belong to a neighbouring topic on purpose.
- `statements.txt`: right and wrong statements and questions, written before any lesson was generated.

Lines of `statements.txt`:

- `+ text`: right, a source sentence or an inference it allows. `- text`: wrong.
- `Q+ question | option / option / option | key | independent answer`: the key is right. `Q-`: the key is wrong. Options may be empty.
